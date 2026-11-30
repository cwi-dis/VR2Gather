using System;
using System.Diagnostics;
using UnityEngine;
using VRT.Core;

using Debug = UnityEngine.Debug;
using Cwipc;
using System.Text;
using VRT.NativeLibraries.Webrtc;
namespace VRT.Transport.WebRTC
{
    using Timestamp = System.Int64;
    using Timedelta = System.Int64;
  
   public class TransportProtocolWebRTC : TransportProtocol
    {
        public static void Register()
        {
            RegisterTransportProtocol("webrtc", AsyncWebRTCWriter.Factory, AsyncWebRTCReader.Factory, AsyncWebRTCReader_Tiled.Factory_Tiled);
        }
        private static TransportProtocolWebRTC _Instance;
        private static string _InstanceURL;
        // Guards _Instance and _InstanceURL: Connect() runs on the main thread, Stop() (via the last
        // Unregister...()) on a worker thread.
        private static readonly object _InstanceLock = new object();

        public string logFileDirectory = null;
        public int debugLevel = 0;

        private string peerSFUAddress;

        // Settable parameters from config.json:
        public string peerExecutablePath;
        public bool peerInWindow = false;
        public bool peerWindowDontClose = false;
        public int peerUDPPort = 8000;
        public string peerIPAddress = "127.0.0.1";
        
        public int myClientId = -1;
        // The connector is initialized and the peer process started (by AllConnectionsDone()). volatile: read by
        // the reader and writer threads.
        public volatile bool peerConnected = false;

        /// <summary>
        /// Whether frames can be sent and received: the connector is initialized and the peer has said it is
        /// ready (#466). Until then readers get nothing and writers don't hand frames to the connector.
        /// </summary>
        public bool IsReady
        {
            get
            {
                // peerConnected first: is_peer_ready() before initialize() or after clean_up() is an error.
                return peerConnected && !peerExited && WebRTCConnectorPinvoke.is_peer_ready() != 0;
            }
        }
        
        private Process peerProcess;
        // The peer process has ended without Stop() asking it to (#466). Readers and writers then stop waiting
        // for it: IsReady is false.
        private volatile bool peerExited = false;
        private volatile bool stopping = false;

        private int nTransmitters = 0;
        private int nReceivers = 0;
        // Guards the Register/Unregister counters, which readers and writers change from their worker
        // threads. Not lock(this), which AllConnectionsDone() holds while it starts the connector and the peer.
        private readonly object registrationLock = new object();
        private int nTransmitterTracks = 0;
        private int nReceiverTracks = 0; // xxxjack needs to be set dynamically
        private int maxReceiverTracks = 9;
        private int nTiles = 1;
        private int nQualities = 1;
     
        public static string Name() {
            return "TransportProtocolWebRTC";
        }

        public static TransportProtocolWebRTC Connect(string url)
        {
            lock (_InstanceLock)
            {
                if (_Instance == null)
                {
                    _Instance = new TransportProtocolWebRTC(url);
                    _InstanceURL = url;
                    return _Instance;
                }
                if (_InstanceURL == url)
                {
                    return _Instance;
                }
            }
            throw new System.Exception($"{Name()}: request connection to {url} but {_InstanceURL} already connected");
        }

        public static TransportProtocolWebRTC GetInstance() {
            return _Instance;
        }
        private TransportProtocolWebRTC(string _url) 
        {
            Uri url = new(_url);
            peerSFUAddress = $"{url.Host}:{url.Port}";
            logFileDirectory = VRTConfig.Instance.TransportWebRTCConfig.logFileDirectory;
            if (!string.IsNullOrEmpty(logFileDirectory))
            {
                // Relative to the config file folder, like other path-typed config fields (#186).
                // force: it is an output directory, which need not exist yet.
                logFileDirectory = VRTConfig.ConfigFilename(logFileDirectory, force:true, label:"WebRTC log directory");
            }
            debugLevel = VRTConfig.Instance.TransportWebRTCConfig.debugLevel;
            WebRTCConnectorPinvoke.ConfigureDebug(logFileDirectory, debugLevel);
        }

        public void SetClientID(int _clientId)
        {
            myClientId = _clientId;
        }

        public void AllConnectionsDone()
        {
            lock(this) {
                if (myClientId < 0) {
                    Debug.LogError($"{Name()}: AllConnectionsDone called but clientID not yet set");
                    return;
                }
                if (peerConnected)
                {
                    Debug.LogWarning($"{Name()}: second call to AllConnectionsDone");
                    return;
                }
                int nTracks = nReceiverTracks;
                if (nTransmitterTracks > nTracks)
                {
                    nTracks = nTransmitterTracks;
                }
                if (maxReceiverTracks > nTracks)
                {
                    nTracks = maxReceiverTracks;
                }

                // Get settings from the config file
                peerExecutablePath = VRTConfig.Instance.TransportWebRTCConfig.peerExecutablePath;
                peerInWindow = VRTConfig.Instance.TransportWebRTCConfig.peerInWindow;
                peerWindowDontClose = VRTConfig.Instance.TransportWebRTCConfig.peerWindowDontClose;
                peerUDPPort = VRTConfig.Instance.TransportWebRTCConfig.peerUDPPort;
                peerIPAddress = VRTConfig.Instance.TransportWebRTCConfig.peerIPAddress;
                if (!string.IsNullOrEmpty(peerExecutablePath)) {
                    // An override peer executable path is set in the config file.
                    // Convert to absolute.
                    string appPath = System.IO.Path.GetDirectoryName(Application.dataPath);
                    peerExecutablePath = System.IO.Path.Combine(appPath, peerExecutablePath);
                } else {
                    string dir = VRT.NativeLibraries.Webrtc.VRTNativeLoader.platformLibrariesPath;
                    peerExecutablePath = System.IO.Path.Combine(dir, "WebRTCSFU-peer.exe");
                }

                Debug.Log($"{Name()}: nReceiver={nReceivers}, nReceiverTracks={nReceiverTracks}, maxReceiverTracks={maxReceiverTracks}, nTransmitters={nTransmitters}, nTransmitterTracks={nTransmitterTracks}, nTracks={nTracks}, nTiles={nTiles}, nQualities={nQualities}");
                //Thread.Sleep(2000);
                int status = WebRTCConnectorPinvoke.initialize(peerIPAddress, (uint)peerUDPPort, peerIPAddress, (uint)peerUDPPort, (uint)nTracks, (uint)myClientId);
                if (status != 0)
                {
                    // The connector says why (API version, socket). Without it nothing can be sent or received;
                    // no peer is started, and readers and writers keep waiting (#466).
                    Debug.LogError($"{Name()}: WebRTCConnector initialize() failed, status={status}. No WebRTC transport in this session.");
                    return;
                }

                // xxxjack this is not correct for built Unity players.
                
                peerProcess = new Process();
                peerProcess.StartInfo.FileName = peerExecutablePath;
                peerProcess.StartInfo.Arguments = $"-p :{peerUDPPort} -i -o -sfu {peerSFUAddress} -c {myClientId} -t {nTiles} -q {nQualities} -l {debugLevel}";
                peerProcess.StartInfo.CreateNoWindow = !peerInWindow;
                peerProcess.EnableRaisingEvents = true;
                peerProcess.Exited += OnPeerExited;
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
                if (peerInWindow && peerWindowDontClose)
                {
                    // xxxjack this will fail if there are spaces in the pathname. But escaping them is impossible on Windows.
                    peerProcess.StartInfo.Arguments = $"/K {peerProcess.StartInfo.FileName} {peerProcess.StartInfo.Arguments}";
                    peerProcess.StartInfo.FileName = "CMD.EXE";
                }
#endif
                Debug.Log($"{Name()}: Start peer: {peerProcess.StartInfo.FileName} {peerProcess.StartInfo.Arguments}");
                try
                {
                    if (!peerProcess.Start())
                    {
                        Debug.LogError($"{Name()}: Cannot start peer");
                        peerProcess = null;
                    }
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"{Name()}: Cannot start peer: {e.Message}");
                    peerProcess = null;
                }
               
                peerConnected = true;
                Debug.Log($"{Name()}: WebRTCConnector initialized, status={status}");
            }
        }

        // The peer process ended. Expected after Stop(); otherwise an error, once (#466).
        private void OnPeerExited(object sender, EventArgs e)
        {
            if (stopping) return;
            peerExited = true;
            int exitCode = -1;
            try
            {
                exitCode = ((Process)sender).ExitCode;
            }
            catch (InvalidOperationException)
            {
            }
            Debug.LogError($"{Name()}: WebRTC peer exited unexpectedly, exit code {exitCode}. No more WebRTC data in this session.");
        }

        public void Stop()
        {
            stopping = true;
            if (nReceivers != 0 || nTransmitters != 0) {
                Debug.LogError($"{Name()}: Stop() called while nReceivers={nReceivers}, nTransmitters={nTransmitters}");
            }
            // Before clean_up(): readers and writers check peerConnected before they call into the connector (#466).
            peerConnected = false;
            WebRTCConnectorPinvoke.clean_up();
            // A stopped connection is not reused: the next session gets a fresh one, with its
            // track and tile counts starting at zero (cwi-dis/VR2Gather#422).
            lock (_InstanceLock)
            {
                if (_Instance == this)
                {
                    _Instance = null;
                    _InstanceURL = null;
                }
            }
            if (peerProcess != null)
            {
                Debug.Log($"{Name()}: Terminating peer");
                try {
                    peerProcess.Kill();
                }
                catch(InvalidOperationException)
                {

                }
            }
        }


        public void RegisterTransmitter(int _nTracks, int _nTiles, int _nQualities)
        {
            if (peerConnected) {
                throw new Exception($"{Name()}: RegisterTransmitter() called after peer started");
            }

            lock (registrationLock)
            {
                nTransmitterTracks += _nTracks;
                nTransmitters++;

                if (_nTiles > nTiles)
                {
                    nTiles = _nTiles;
                }
                if (_nQualities > nQualities) {
                    nQualities = _nQualities;
                }
            }
        }

        public void RegisterReceiver(int _nTracks)
        {
#if disabled
            // Unfortunately this doesn't work: the receivers aren't started until the
            // session is well underway.
            if (peerConnected) {
                throw new Exception($"{Name()}: RegisterReceiver() called after peer started");
            }
#endif
            lock (registrationLock)
            {
                nReceiverTracks += _nTracks;
                if (nReceiverTracks > maxReceiverTracks) {
                    Debug.LogWarning($"{Name()}: Too many receiver tracks: {nReceiverTracks}, max={maxReceiverTracks}");
                }
                nReceivers++;
            }
        }

        public void UnregisterTransmitter()
        {
            lock (registrationLock)
            {
                nTransmitters--;
                if (nTransmitters <= 0 && nReceivers <= 0)
                {
                    Stop();
                }
            }
        }

        public void UnregisterReceiver()
        {
            lock (registrationLock)
            {
                nReceivers--;
                if (nTransmitters <= 0 && nReceivers <= 0)
                {
                    Stop();
                }
            }
        }

        public bool SetTileQualities(int[] tileQualities)
        {
            {
                if (!peerConnected)
                {
                    Debug.LogWarning($"{Name()}: SetTileQualities() called before peer connection");
                    return false;
                }
                Debug.Log($"{Name()}: Send a control message to the SFU to adjust the delivered tile qualities to {string.Join(",", tileQualities)}");
                // TODO: Insert the correct peer ID here instead of 0
                string message = "0," + string.Join(",", tileQualities);
                byte[] byteArray = Encoding.UTF8.GetBytes(message);
                unsafe
                {
                    fixed (byte* bytePointer = byteArray)
                    {
                        return WebRTCConnectorPinvoke.send_control_packet(bytePointer, (uint)byteArray.Length) > -1;
                    }
                }
            }
        }

        public NativeMemoryChunk GetNextTile(int _clientId, int thread_index, uint fourcc)
        {
            // Nothing to get until the peer is ready; the reader just tries again (#466).
            if (!IsReady)
            {
                return null;
            }
            // [jvdhooft]
            // xxxjack the following code is very inefficient (all data is copied).
            // See the comment in AsyncWebRTCWriter for details, but suffice it to say here that it's much better if
            // retreive_tile had two sets of pointer, len.
            int p_size = WebRTCConnectorPinvoke.get_tile_size((uint)_clientId, (uint)thread_index);
            if (p_size <= 0)
            {
                return null;
            }
            Debug.Log($"{Name()}: WebRTC frame available for {thread_index}, size={p_size}");
            byte[] messageBuffer = new byte[p_size];
            unsafe
            {
                fixed (byte* bufferPointer = messageBuffer)
                {
                    WebRTCConnectorPinvoke.retrieve_tile(bufferPointer, (uint)p_size, (uint)_clientId, (uint)thread_index);
                }
            }
            return FrameFromMessage(messageBuffer, fourcc);
        }

        // A received message is a 16-byte header (4CC, data length, timestamp) and the data. Returns null, after an
        // error, for a message that doesn't fit its header or has the wrong 4CC (#468).
        private NativeMemoryChunk FrameFromMessage(byte[] messageBuffer, uint fourcc)
        {
            const int headerSize = 16;
            if (messageBuffer.Length < headerSize)
            {
                Debug.LogError($"{Name()}: received frame of {messageBuffer.Length} bytes, shorter than its header; dropped");
                return null;
            }
            uint fourccReceived = BitConverter.ToUInt32(messageBuffer, 0);
            if (fourccReceived != fourcc)
            {
                Debug.LogError($"{Name()}: expected 4CC 0x{fourcc:x} got 0x{fourccReceived:x}; frame dropped");
                return null;
            }
            int dataSize = BitConverter.ToInt32(messageBuffer, 4);
            if (dataSize < 0 || dataSize > messageBuffer.Length - headerSize)
            {
                Debug.LogError($"{Name()}: received frame says {dataSize} bytes of data but has {messageBuffer.Length - headerSize}; dropped");
                return null;
            }
            Timestamp timestamp = BitConverter.ToInt64(messageBuffer, 8);
            NativeMemoryChunk mc = new NativeMemoryChunk(dataSize);
            mc.metadata.timestamp = timestamp;
            System.Runtime.InteropServices.Marshal.Copy(messageBuffer, headerSize, mc.pointer, dataSize);
            return mc;
        }

        public bool SendTile(NativeMemoryChunk mc, int tile_number, int quality, uint fourcc)
        {
            // The writer only calls this when IsReady (#466); this is the race with Stop(). We own mc: free it.
            if (!peerConnected)
            {
                mc.free();
                return false;
            }
            // [jvdhooft]
            // xxxjack the following code is very inefficient (all data is copied).
            // NativeMemoryChunk has the data in an unmanaged buffer, and here we are copying it back to a
            // managed byte array so that we can prepend the header.
            //
            // It would be better if send_tile would have two ptr, len sets so we could use the first one for the header
            // and the second one for the data.
            byte[] hdr = new byte[16];
            var hdr1 = BitConverter.GetBytes(fourcc);
            hdr1.CopyTo(hdr, 0);
            var hdr2 = BitConverter.GetBytes((Int32)mc.length);
            hdr2.CopyTo(hdr, 4);
            var hdr3 = BitConverter.GetBytes(mc.metadata.timestamp);
            hdr3.CopyTo(hdr, 8);
            var buf = new byte[mc.length];
            System.Runtime.InteropServices.Marshal.Copy(mc.pointer, buf, 0, mc.length);
            mc.free();
            byte[] messageBuffer = new byte[hdr.Length + buf.Length];
            System.Buffer.BlockCopy(hdr, 0, messageBuffer, 0, hdr.Length);
            System.Buffer.BlockCopy(buf, 0, messageBuffer, hdr.Length, buf.Length);
            int actualLength;
            int dataLength = hdr.Length + buf.Length;
            unsafe
            {
                fixed(byte* bufferPointer = messageBuffer)
                {
                    actualLength = WebRTCConnectorPinvoke.send_tile(bufferPointer, (uint)dataLength, (uint)tile_number, (uint)quality);
                }
            }
            if (actualLength < dataLength) {
                Debug.LogWarning($"{Name()}: send_tile(..., {dataLength}) returned {actualLength}");
            }
            return true;                  
        }
    
        public NativeMemoryChunk GetNextAudioFrame(int _clientId, uint fourcc)
        {
            // Nothing to get until the peer is ready; the reader just tries again (#466).
            if (!IsReady)
            {
                return null;
            }
            // [jvdhooft]
            // xxxjack the following code is very inefficient (all data is copied).
            // See the comment in AsyncWebRTCWriter for details, but suffice it to say here that it's much better if
            // retreive_tile had two sets of pointer, len.
            int p_size = WebRTCConnectorPinvoke.get_audio_size((uint)_clientId);
            if (p_size <= 0)
            {
                return null;
            }
            Debug.Log($"{Name()}: WebRTC audio frame available, size={p_size}");
            byte[] messageBuffer = new byte[p_size];
            unsafe
            {
                fixed (byte* bufferPointer = messageBuffer)
                {
                    WebRTCConnectorPinvoke.retrieve_audio(bufferPointer, (uint)p_size, (uint)_clientId);
                }
            }
            return FrameFromMessage(messageBuffer, fourcc);
        }

        public bool SendAudioFrame(NativeMemoryChunk mc, uint fourcc)
        {
            // The writer only calls this when IsReady (#466); this is the race with Stop(). We own mc: free it.
            if (!peerConnected)
            {
                mc.free();
                return false;
            }
            // [jvdhooft]
            // xxxjack the following code is very inefficient (all data is copied).
            // NativeMemoryChunk has the data in an unmanaged buffer, and here we are copying it back to a
            // managed byte array so that we can prepend the header.
            //
            // It would be better if send_tile would have two ptr, len sets so we could use the first one for the header
            // and the second one for the data.
            byte[] hdr = new byte[16];
            var hdr1 = BitConverter.GetBytes(fourcc);
            hdr1.CopyTo(hdr, 0);
            var hdr2 = BitConverter.GetBytes((Int32)mc.length);
            hdr2.CopyTo(hdr, 4);
            var hdr3 = BitConverter.GetBytes(mc.metadata.timestamp);
            hdr3.CopyTo(hdr, 8);
            var buf = new byte[mc.length];
            System.Runtime.InteropServices.Marshal.Copy(mc.pointer, buf, 0, mc.length);
            mc.free();
            byte[] messageBuffer = new byte[hdr.Length + buf.Length];
            System.Buffer.BlockCopy(hdr, 0, messageBuffer, 0, hdr.Length);
            System.Buffer.BlockCopy(buf, 0, messageBuffer, hdr.Length, buf.Length);
            int actualLength;
            int dataLength = hdr.Length + buf.Length;
            unsafe
            {
                fixed(byte* bufferPointer = messageBuffer)
                {
                    actualLength = WebRTCConnectorPinvoke.send_audio(bufferPointer, (uint)dataLength);
                }
            }
            if (actualLength < dataLength) {
                Debug.LogWarning($"{Name()}: send_audio(..., {dataLength}) returned {actualLength}");
            }
            return true;                  
        }
    }
}
