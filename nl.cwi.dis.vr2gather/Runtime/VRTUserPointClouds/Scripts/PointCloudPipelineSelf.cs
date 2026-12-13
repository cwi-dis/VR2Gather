using UnityEngine;
using VRT.Core;
#if !VRT_WITHOUT_STATS
using Statistics = Cwipc.Statistics;
#endif
using VRT.UserRepresentation.Voice;
using VRT.Orchestrator;
using Cwipc;
using VRT.Pilots.Common;

namespace VRT.UserRepresentation.PointCloud
{
    using OutgoingStreamDescription = Cwipc.StreamSupport.OutgoingStreamDescription;
    using IncomingTileDescription = Cwipc.StreamSupport.IncomingTileDescription;
    using EncoderStreamDescription = Cwipc.StreamSupport.EncoderStreamDescription;
    using PointCloudNetworkTileDescription = Cwipc.StreamSupport.PointCloudNetworkTileDescription;
    using static VRT.Core.VRTConfig.RepresentationConfigType;

    public class PointCloudPipelineSelf : PointCloudPipelineBase, IPointCloudPositionProvider
    {
        protected AsyncPointCloudReader reader;
        public AsyncPointCloudReader GetReader() { return reader; }
        protected AbstractPointCloudEncoder encoder;
        protected ITransportProtocolWriter writer;

        public static void Register()
        {
            RegisterPipelineClass(true, UserRepresentationType.PointCloud, AddPipelineComponent);
        }

        protected static BasePipeline AddPipelineComponent(GameObject dst, UserRepresentationType i)
        {
            return dst.AddComponent<PointCloudPipelineSelf>();
        }


        /// <summary> Orchestrator based Init. Start is called before the first frame update </summary> 
        /// <param name="cfg"> Config file json </param>
        /// <param name="url_pcc"> The url for pointclouds from sfuData of the Orchestrator </param> 
        /// <param name="url_audio"> The url for audio from sfuData of the Orchestrator </param>
        /// <param name="calibrationMode"> Bool to enter in calib mode and don't encode and send your own PC </param>
        public override BasePipeline Init(bool isLocalPlayer, object _user, bool preview = false, GameObject playerGO = null)
        {
            if (!isLocalPlayer)
            {
                Debug.LogError("${Name()}: Init() called with isLocalPlayer==false");
            }
            //
            // Decoder queue size needs to be large for tiled receivers, so we never drop a packet for one
            // tile (because it would mean that the other tiles with the same timestamp become useless)
            //
            if (CwipcConfig.Instance.decoderQueueSizeOverride > 0) pcDecoderQueueSize = CwipcConfig.Instance.decoderQueueSizeOverride;
            //
            // PreparerQueueSize needs to be large enough that there is enough storage in it to handle the
            // largest conceivable latency needed by the Synchronizer.
            //
            if (CwipcConfig.Instance.preparerQueueSizeOverride > 0) pcPreparerQueueSize = CwipcConfig.Instance.preparerQueueSizeOverride;
            user = (User)_user;
            if (!preview)
            {
                SetupConfigDistributors();
            }

            // xxxjack this links synchronizer for all instances, including self. Is that correct?
            if (synchronizer != null)
            {
                Debug.LogWarning($"{Name()}: self-user synchronizer != null");
            }
            // xxxjack this links tileSelector for all instances, including self. Is that correct?
            // xxxjack also: it my also reuse tileSelector for all instances. That is definitely not correct.
            if (tileSelector != null)
            {
                Debug.LogWarning($"{Name()}: self-user tileSelector != null");
            }
           
#if !VRT_WITHOUT_STATS
            int selfness = preview ? -1 : 1;
            string proto = "";
            if (!preview) proto = $", proto={SessionConfig.Instance.protocolType}";
            Statistics.Output(Name(), $"self={selfness}, userid={user.userId}, representation={VRTConfig.Instance.RepresentationConfig.representation}{proto}");
#endif
            _InitForSelfUser(preview);
            
            return this;
        }

        protected void _InitForSelfUser(bool preview)
        {
            var config = VRTConfig.Instance.RepresentationConfig.RepresentationPointcloudConfig;
            isSource = true;
            if (synchronizer != null)
            {
                // We disable the synchronizer for self. It serves
                // no practical purpose and emits confusing stats: lines.
                Debug.Log($"{Name()}: disabling {synchronizer.Name()} for self-view");
                synchronizer.disable();
                synchronizer = null;
            }
            if (tileSelector != null)
            {
                // We disable the tileSelector for self. It serves
                // no practical purpose.
                Debug.Log($"{Name()}: disabling {tileSelector.Name()} for self-view");
                tileSelector.gameObject.SetActive(false);
                tileSelector = null;
            }
            //
            // Create renderer and preparer for self-view.
            //
            QueueThreadSafe selfPreparerQueue = _CreateRendererAndPreparer();
            _ConfigureHeadDetector();

            //
            // Allocate queues we need for this sourceType
            //
            bool wantsTransmission = !preview && VRTOrchestratorSingleton.Comm.IsNetworked;
            if (wantsTransmission && user.sfuData == null)
            {
                Debug.LogError($"{Name()}: self user has no sfuData, not transmitting point cloud: other participants will not see it");
                wantsTransmission = false;
            }
            if (!wantsTransmission)
            {
                encoderQueue = null;
            }
            else
            {
                encoderQueue = new QueueThreadSafe("PCEncoder", 2, true);
            }
            //
            // Ensure we can determine from the log file who this is.
            //

            //
            // Create reader
            //
            reader = PointCloudCapturerFactory.Create(config, selfPreparerQueue, encoderQueue);


            if (wantsTransmission)
            {
                // Which encoder do we want?
                string pointcloudCodec = SessionConfig.Instance.pointCloudCodec;
               // For TCP we want short queues and we want them leaky (so we don't hang)
                bool leakyQueues = SessionConfig.Instance.protocolType == "tcp";
                //
                // Determine tiles to transmit
                //
                Cwipc.PointCloudTileDescription[] tilesToTransmit = null;
                if (VRTConfig.Instance.PointCloudTransmissionConfig.tiled)
                {
                    tilesToTransmit = reader.getTiles();
                    if (tilesToTransmit != null && tilesToTransmit.Length > 1)
                    {
                        // Skip tile 0, it is the untiled cloud that has all points.
                        tilesToTransmit = tilesToTransmit[1..];
                        for (int i = 0; i < tilesToTransmit.Length; i++)
                        {
                            // The "normal" entries are actually more like "camera position".
                            // convert to unit vectors
                            tilesToTransmit[i].normal = Vector3.Normalize(tilesToTransmit[i].normal);
                            Debug.Log($"{Name()}: tiling sender: tile {i}: orientation=({tilesToTransmit[i].normal.x}, {tilesToTransmit[i].normal.y}, {tilesToTransmit[i].normal.z}), camName={tilesToTransmit[i].cameraName}, mask={tilesToTransmit[i].cameraMask}");
                        }
                    }
                }
                if (tilesToTransmit == null)
                {
                    // If we don't want tiled sending, or the source isn't tiled, we invent a tile description
                    tilesToTransmit = new PointCloudTileDescription[1]
                    {
                        new PointCloudTileDescription()
                        {
                            cameraMask=0,
                            cameraName="untiled",
                            normal=Vector3.zero
                        }
                    };
                }
                //
                // allocate and initialize per-stream outgoing stream datastructures
                //
                _CreateDescriptionsForOutgoing(tilesToTransmit, VRTConfig.Instance.PointCloudTransmissionConfig.EncoderConfigs, leakyQueues);


                //
                // Create encoders for transmission
                //
                switch (pointcloudCodec)
                {
                    case "cwi0":
                        encoder = new AsyncPCNullEncoder(encoderQueue, encoderStreamDescriptions);
                        break;
                    case "cwi1":
                        encoder = new AsyncPCEncoder(encoderQueue, encoderStreamDescriptions);
                        break;
                    default:
                        throw new System.Exception($"{Name()}: Unknown pointcloudCodec \"{pointcloudCodec}\"");
                }

                //
                // Create correct writer for PC transmission
                //
                // We need some backward-compatibility hacks, depending on protocol type.
                string url = user.sfuData.url_gen;
                string proto = SessionConfig.Instance.protocolType;
                switch (proto)
                {
                    case "tcp":
                        url = VRTConfig.Instance.RepresentationConfig.userRepresentationTCPUrl;
                        break;
                }
                writer = TransportProtocol.NewWriter(proto).Init(url, user.userId, "pointcloud", pointcloudCodec, outgoingStreamDescriptions);
               

#if !VRT_WITHOUT_STATS
                Statistics.Output(Name(), $"reader={reader.Name()}, encoder={encoder.Name()}, writer={writer.Name()}, ntile={tilesToTransmit.Length}, nquality={VRTConfig.Instance.PointCloudTransmissionConfig.EncoderConfigs.Length}, nStream={outgoingStreamDescriptions.Length}");
#endif
            }
        }

        protected override void OnDestroy()
        {
            reader?.StopAndWait();
            encoder?.StopAndWait();
            writer?.StopAndWait();

            base.OnDestroy();
        }


        private void _CreateDescriptionsForOutgoing(Cwipc.PointCloudTileDescription[] tilesToTransmit, VRTConfig.PointCloudTransmissionConfigType.EncoderConfigType[] Encoders, bool leakyQueues)
        {
            int[] octreeBitsArray = new int[Encoders.Length];
            for (int i = 0; i < Encoders.Length; i++)
            {
                octreeBitsArray[i] = Encoders[i].octreeBits;
            }
            int nTileToTransmit = tilesToTransmit.Length;
            int minTileNum = nTileToTransmit == 1 ? 0 : 1;
            int nQuality = Encoders.Length;
            int nStream = nQuality * nTileToTransmit;
            Debug.Log($"{Name()}: tiling sender: minTileNum={minTileNum}, nTile={nTileToTransmit}, nQuality={nQuality}, nStream={nStream}");
            if (nStream == 0)
            {
                Debug.LogWarning($"{Name()}: no point cloud streams to transmit (nTile={nTileToTransmit}, nQuality={nQuality}): other participants will not see this point cloud. Check PointCloudTransmissionConfig.EncoderConfigs.");
            }
            //
            // Create all three sets of descriptions needed.
            //
            encoderStreamDescriptions = StreamSupport.CreateEncoderStreamDescription(tilesToTransmit, octreeBitsArray);
            outgoingStreamDescriptions = StreamSupport.CreateOutgoingStreamDescription(tilesToTransmit, octreeBitsArray);
            networkTileDescription = StreamSupport.CreateNetworkTileDescription(tilesToTransmit, octreeBitsArray);
            //
            // Create the queues and link the encoders and transmitters together through their individual queues.
            //
            // For the TCP connections we want legth 1 leaky queues. For
            // DASH we want length 2 non-leaky queues.
            bool e2tQueueDrop = false;
            int e2tQueueSize = 2;
            if (leakyQueues)
            {
                e2tQueueDrop = true;
                e2tQueueSize = 1;
            }
            for (int tileNum = 0; tileNum < nTileToTransmit; tileNum++)
            {
                for (int qualityNum = 0; qualityNum < nQuality; qualityNum++)
                {
                    int streamNum = tileNum * nQuality + qualityNum;
                    QueueThreadSafe thisQueue = new QueueThreadSafe($"PCEncoder{tileNum}_{qualityNum}", e2tQueueSize, e2tQueueDrop);
                    encoderStreamDescriptions[streamNum].outQueue = thisQueue;
                    outgoingStreamDescriptions[streamNum].inQueue = thisQueue;
                }
            }
        }

        public void SetCrop(float[] _bbox)
        {
            if (!isSource)
            {
                Debug.LogError($"Programmer error: {Name()}: SetCrop called for pipeline that is not a source");
                return;
            }
            AsyncPointCloudReader pcReader = reader as AsyncPointCloudReader;
            if (pcReader == null)
            {
                Debug.Log($"{Name()}: SetCrop: not a PCReader");
                return;
            }
            pcReader.SetCrop(_bbox);
        }

        public void ClearCrop()
        {
            SetCrop(null);
        }

        public PointCloudNetworkTileDescription GetTilingConfig()
        {
            if (!isSource)
            {
                Debug.LogError($"Programmer error: {Name()}: GetTilingConfig called for pipeline that is not a source");
                return new PointCloudNetworkTileDescription();
            }
            // xxxjack we need to update the orientation vectors, or we need an extra call to get rotation parameters.
            return networkTileDescription;
        }

        public new SyncConfig GetSyncConfig()
        {
            SyncConfig rv = new SyncConfig();
            if (!isSource)
            {
                Debug.LogError($"Programmer error: {Name()}: GetSyncConfig called for pipeline that is not a source");
                return rv;
            }

            if (writer == null)
            {
                return rv;
            }
            if (writer is AsyncWriter pcWriter)
            {
                rv.visuals = pcWriter.GetSyncInfo();
            }
            else
            {
                Debug.LogError($"{Name()}: GetSyncConfig: isSource, but writer is not a BaseWriter");
            }
            // The voice sender object is nested in another object on our parent object, so getting at it is difficult:
            VoicePipelineSelf voiceSender = gameObject.transform.parent.GetComponentInChildren<VoicePipelineSelf>();
            if (voiceSender != null)
            {
                rv.audio = voiceSender.GetSyncInfo();
            }
            Debug.Log($"{Name()}: GetSyncConfig: visual {rv.visuals.wallClockTime}={rv.visuals.streamClockTime}, audio {rv.audio.wallClockTime}={rv.audio.streamClockTime}");
            return rv;
        }

        public Vector3? GetPosition()
        {
            AsyncPointCloudReader pcReader = reader as AsyncPointCloudReader;
            if (pcReader == null)
            {
                return null;
            }
            return pcReader.GetPosition();
        }

        // Pass-through, until cwi-dis/cwipc_unity#107.
        public DetectedHead? DetectHead(bool octreeVoxelization = false)
        {
            AsyncPointCloudReader pcReader = reader as AsyncPointCloudReader;
            if (pcReader == null)
            {
                return null;
            }
            return pcReader.DetectHead(octreeVoxelization);
        }

        // Head plus which way the body faces, for the self-calibration of the reset view (#482).
        // Without this the interface's default is used, which never knows the body forward.
        public DetectedBody? DetectBody(bool octreeVoxelization = false)
        {
            AsyncPointCloudReader pcReader = reader as AsyncPointCloudReader;
            if (pcReader == null)
            {
                return null;
            }
            return pcReader.DetectBody(octreeVoxelization);
        }

        // The cameraconfig of a live capture, so the reset view knows where the cameras are (#482).
        public string GetCaptureConfig()
        {
            AsyncPointCloudReader pcReader = reader as AsyncPointCloudReader;
            if (pcReader == null)
            {
                return null;
            }
            return pcReader.GetCaptureConfig();
        }

        /// <summary>
        /// Configure the head detector of the self player from config.json (#474). The detector
        /// itself always runs: the self-calibration and the reset view need it (#482). The config
        /// only decides whether it writes the detected head as stats records, and whether the
        /// indicator (in the prefab, inactive) is shown.
        /// </summary>
        void _ConfigureHeadDetector()
        {
            var cfg = VRTConfig.Instance.HeadDetectorConfig;
            if (!TryGetComponent(out HeadDetector detector)) return;
            detector.writeStats = cfg.enabled;
            detector.detectionInterval = cfg.detectionInterval;
            HeadIndicator indicator = GetComponentInChildren<HeadIndicator>(true);
            if (indicator != null) indicator.gameObject.SetActive(cfg.enabled && cfg.showIndicator);
        }

        public int GetCameraCount()
        {
            AsyncPointCloudReader pcReader = reader as AsyncPointCloudReader;
            if (pcReader == null)
            {
                return 0;
            }
            return pcReader.GetCameraCount();
        }
    }
}

