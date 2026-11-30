using System;
using System.Threading;
using UnityEngine;
using VRT.Core;
using VRT.Orchestrator;
using Cwipc;
using VRT.NativeLibraries.Webrtc;

#if !VRT_WITHOUT_STATS
using Statistics = Cwipc.Statistics;
#endif

namespace VRT.Transport.WebRTC
{
    using Timestamp = System.Int64;
    using Timedelta = System.Int64;
    using IncomingTileDescription = Cwipc.StreamSupport.IncomingTileDescription;

    /// <summary>
    /// Receives the frames of one stream of one remote participant over WebRTC, through the shared
    /// TransportProtocolWebRTC connection, and puts them in an output queue. Each frame starts with a 16-byte
    /// header: 4 bytes 4CC, 4 bytes frame data length and 8 bytes timestamp, no endianness conversion.
    /// <seealso cref="AsyncWebRTCWriter"/>
    /// </summary>
    public class AsyncWebRTCReader : AsyncReader, ITransportProtocolReader
    {
            static public ITransportProtocolReader Factory()
        {
            return new AsyncWebRTCReader();
        }

        protected class ReceiverInfo
        {
            public QueueThreadSafe outQueue;
            public object tileDescriptor;
            public int tileNumber = -1;
            public uint fourcc;
        }
        protected ReceiverInfo[] receivers;
        static int instanceCounter = 0;
        int instanceNumber = instanceCounter++;

        protected int clientId; // WebRTC client ID for the client we are receiving from.

        protected TransportProtocolWebRTC connection;

        protected bool isAudio;
        
        public override string Name()
        {
            return $"{GetType().Name}#{instanceNumber}";
        }

        // xxxjack Unsure whether we need a pull-thread for WebRTC. Maybe the package gives us per-stream
        // callbacks, then we don't need a thread.
        // But we should make sure (eventually) that the callbacks don't happen on the main thread, where they
        // will interfere with the update loop.
        protected class WebRTCPullThread
        {
            AsyncWebRTCReader parent;
            volatile bool stopping = false;
            int thread_index;
            ReceiverInfo receiverInfo;
            System.Threading.Thread myThread;
            
            public WebRTCPullThread(AsyncWebRTCReader _parent, int _thread_index, ReceiverInfo _receiverInfo)
            {
                parent = _parent;
                thread_index = _thread_index;
                receiverInfo = _receiverInfo;
                myThread = new System.Threading.Thread(run);
                myThread.Name = Name();
                // A thread that doesn't stop must not keep the application from quitting (cwi-dis/cwipc_unity#82, rule 5).
                myThread.IsBackground = true;
#if !VRT_WITHOUT_STATS
                stats = new Stats(Name(), this);
#endif
            }

            public string Name()
            {
                return $"{parent.Name()}.{thread_index}";
            }

            // The connector's receive counters of our stream, cumulative (#465). False if there are none (yet):
            // nothing of the stream has arrived, or the connection is gone.
            bool ReadReceiveStats(out receive_stats st)
            {
                st = receive_stats.Create();
                TransportProtocolWebRTC conn = parent.connection;
                // peerConnected first: after clean_up() the connector reports the call as an error.
                if (conn == null || !conn.peerConnected) return false;
                int rv = parent.isAudio
                    ? WebRTCConnectorPinvoke.get_audio_receive_stats((uint)parent.clientId, ref st)
                    : WebRTCConnectorPinvoke.get_tile_receive_stats((uint)parent.clientId, (uint)thread_index, ref st);
                return rv == 0;
            }

            public void Start()
            {
                myThread.Start();
            }

            public void Stop() {
                stopping = true;
                // [jvdhooft]
                Debug.Log($"{Name()}: Thread stopping");
            }



            public bool Join(int joinTimeout)
            {
                return AsyncWorker.JoinHelperThread(myThread, joinTimeout, parent.Name());
            }



            protected void run()
            {
                try
                {
                    while (!stopping)
                    {
                        //
                        // First check whether we should terminate, and otherwise whether we have nay work to do currently.
                        //
                        if (receiverInfo == null || receiverInfo.outQueue.IsClosed())
                        {
                            return;
                        }
                        NativeMemoryChunk mc;
                        if (parent.isAudio) {
                            mc = parent.connection.GetNextAudioFrame(parent.clientId, receiverInfo.fourcc);
                        }
                        else
                        {
                            mc = parent.connection.GetNextTile(parent.clientId, thread_index, receiverInfo.fourcc);
                        }
                        if (mc != null)
                        {
                            // Before Enqueue(): after it the queue or its consumer may have freed mc.
                            int nBytes = mc.length;
                            bool ok = receiverInfo.outQueue.Enqueue(mc);
#if !VRT_WITHOUT_STATS
                            // A failed Enqueue() while stopping is teardown (Stop() closes the queue), not a drop (#457).
                            stats.statsUpdate(nBytes, !ok && parent.isRunning);
#endif
                        } else
                        {
                            Thread.Sleep(1);
                        }
                    }
                 }
#pragma warning disable CS0168
                catch (System.Exception e)
                {
                    if (!stopping)
                    {
#if UNITY_EDITOR
                        throw;
#else
                        Debug.Log($"{Name()}: Exception: {e.Message} Stack: {e.StackTrace}");
                        Debug.LogError("Error while receiving visual representation or audio from another participant");
#endif
                    }
                }
                finally
                {
                    // However this thread ends: its final stats record (#451).
#if !VRT_WITHOUT_STATS
                    stats.Final();
#endif
                }

            }

#if !VRT_WITHOUT_STATS
            protected class Stats : Statistics
            {
                WebRTCPullThread owner;
                public Stats(string name, WebRTCPullThread _owner) : base(name)
                {
                    owner = _owner;
                }

                double statsTotalBytes;
                double statsTotalPackets;
                int statsAggregatePackets;
                double statsDroppedPackets;
                // The connector's counters at the previous record; the record gets the differences (#465).
                receive_stats previousCounters;
                
                public void statsUpdate(int nBytes, bool dropped)
                {
                    lock (statsLock)
                    {
                        statsTotalBytes += nBytes;
                        statsTotalPackets++;
                        statsAggregatePackets++;
                        if (dropped)
                        {
                            statsDroppedPackets++;
                            OutputDrop(DropReason.Full);
                        }
                        MaybeOutput();
                    }
                }

                protected override void OutputAggregate()
                {
                    // Frames lost before they reached us (#465): in the network (incomplete, missing) or in the
                    // connector (skipped, late), and packets the connector rejected.
                    double incomplete = 0, missing = 0, skipped = 0, late = 0, rejected = 0;
                    // As doubles: frames_missing can go down (a late packet makes a missing frame pending).
                    if (owner.ReadReceiveStats(out receive_stats now))
                    {
                        incomplete = (double)now.frames_incomplete - previousCounters.frames_incomplete;
                        missing = (double)now.frames_missing - previousCounters.frames_missing;
                        skipped = (double)now.frames_skipped - previousCounters.frames_skipped;
                        late = (double)now.frames_late - previousCounters.frames_late;
                        rejected = (double)now.packets_rejected - previousCounters.packets_rejected;
                        previousCounters = now;
                    }
                    OutputFields(
                        Rate("fps", statsTotalPackets),
                        Rate("fps_dropped", statsDroppedPackets),
                        Rate("fps_incomplete", incomplete),
                        Rate("fps_missing", missing),
                        Rate("fps_skipped", skipped),
                        Rate("fps_late", late),
                        Rate("fps_rejected", rejected),
                        Rate("receive_bandwidth", statsTotalBytes, "F0"),
                        Average("bytes_per_packet", statsTotalBytes, statsTotalPackets, "F0"),
                        Field("aggregate_packets", statsAggregatePackets),
                        Field("n_packets", statsTotalPackets),
                        Field("n_dropped", statsDroppedPackets),
                        Field("n_incomplete", incomplete),
                        Field("n_missing", missing),
                        Field("n_skipped", skipped),
                        Field("n_late", late),
                        Field("n_rejected", rejected),
                        Field("bytes", statsTotalBytes));
                    statsTotalBytes = 0;
                    statsTotalPackets = 0;
                    statsDroppedPackets = 0;
                }
            }

            protected Stats stats;
#endif
        }
        WebRTCPullThread[] threads;

        /// <summary>
        /// Create a WebRTC reader for one stream of the participant userId.
        /// The URL is that of the SFU.
        /// </summary>
        /// <param name="_url">The server to connect to</param>
        /// <param name="fourcc">The 4CC of the frames expected on the stream</param>
        /// <param name="outQueue">The queue into which received frames will be deposited</param>
        public ITransportProtocolReader Init(string _url, string userId, string streamName, int streamNumber, string fourcc, QueueThreadSafe outQueue)
        {
            NoUpdateCallsNeeded();
            lock (this)
            {
                connection = TransportProtocolWebRTC.Connect(_url);
                isAudio = (streamName == "audio");
                clientId = GetClientIdFromUserId(userId);
                Debug.Log($"{Name()}: Use client-id {clientId} for remote sender");
                CheckClientId();
                receivers = new ReceiverInfo[]
                {
                    new ReceiverInfo()
                    {
                        outQueue = outQueue,
                        fourcc = StreamSupport.VRT_4CC(fourcc[0], fourcc[1], fourcc[2], fourcc[3])
                    },
                };
#if !VRT_WITHOUT_STATS
                Statistics.Output(Name(), $"url={_url}, stream={streamName}, nStream={1}, clientId={clientId}");
#endif
                Start();
            }
            return this;
        }

        protected int GetClientIdFromUserId(string userId) {
            User user = VRTOrchestratorSingleton.Comm.CurrentSession.GetUser(userId);
            return user.webRTCClientId;
        }

        // Once, in Init(): the pull threads don't check it (#468).
        protected void CheckClientId()
        {
            if (clientId <= 0)
            {
                Debug.LogError($"{Name()}: no valid WebRTC client ID for the remote participant: {clientId}");
            }
        }

        public override void Stop()
        {
            // Only signal here, on the main thread; the joining is done in AsyncOnStop() (cwi-dis/cwipc_unity#82, rule 4).
            base.Stop();
            _closeQueues();
            if (debugThreading) Debug.Log($"{Name()}: Stopping threads");
            foreach(var t in threads)
            {
                t.Stop();
            }
        }

        public override void AsyncOnStop()
        {
            // Join the pull threads before unregistering: the last UnregisterReceiver() cleans up the
            // native WebRTC connector, which the pull threads may still be calling into.
            // A thread that doesn't stop in time is left running (logged, stats record); we unregister anyway.
            foreach (var t in threads)
            {
                t.Join(joinTimeout);
            }
            connection.UnregisterReceiver();
            base.AsyncOnStop();
        }

        protected override void Start()
        {
            // Everything the threads use exists before any thread starts; base.Start() last (rule 3).
            connection.RegisterReceiver(receivers.Length);
            InitThreads();
            base.Start();
        }

        protected override void AsyncUpdate()
        {
        }

        protected void InitThreads()
        {
            lock (this)
            {
                int threadCount = receivers.Length;
                threads = new WebRTCPullThread[threadCount];
                for (int i = 0; i < threadCount; i++)
                {
                    threads[i] = new WebRTCPullThread(this, i, receivers[i]);
                    string msg = $"pull_thread={threads[i].Name()}, clientId={clientId}, index={i}";
                    if (receivers[i].tileNumber >= 0)
                    {
                        msg += $", tile={receivers[i].tileNumber}";
                    }
#if !VRT_WITHOUT_STATS
                    Statistics.Output(Name(), msg);
#endif
                }
                foreach (var t in threads)
                {
                    t.Start();
                }
            }
        }
        private void _closeQueues()
        {
            foreach (var r in receivers)
            {
                var oq = r.outQueue;
                if (!oq.IsClosed()) oq.Close();
            }
        }
    }
}
