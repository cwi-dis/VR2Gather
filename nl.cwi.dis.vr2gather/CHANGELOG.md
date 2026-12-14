# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [next] - unreleased

- Porting Check: checks for the Calibration layer the point cloud reset view needs, with a Fix (#483)

## [1.4.10] - 2026-12-14

- The self player calibrates its point cloud to the HMD automatically, with cwipc_unity's reset view in a calibration world; the calibration survives scene changes, and putting the headset back on only needs a quick re-fit (#482, cwi-dis/cwipc_unity#108, cwi-dis/cwipc_unity#119)
- Windows players no longer crash on the first Orbbec point cloud (cwi-dis/cwipc_unity#118)
- CI no longer builds on an Intel Mac (Homebrew has no Intel bottles for cwipc's dependencies any more); the macOS player is still universal (#431)
- The macOS player's signature survives the zip, so macOS no longer calls a downloaded player "damaged" (#469)
- Requires cwipc_unity 8.3.5

## [1.4.9] - 2026-12-08

- Self point cloud and position playback stay together: a position playback speed factor `PositionRecorderConfig.playbackSpeed`, and a head detector to measure the drift (#476, #474, cwi-dis/cwipc_unity#106)
- Requires cwipc_unity 8.3.2

## [1.4.8] - 2026-12-03

- `targetFrameRate` in `config.json` also turns vsync off, so the frame rate cap works without a display (#473)
- macOS players from the CI: the app is signed again after the native libraries are copied in (#469)
- CI builds with cwipc 8.3.1 (cwi-dis/cwipc#354)

## [1.4.7] - 2026-12-01

- Statistics for the 2024-spirit-lldash measurements: a final record from every component, a record for every dropped frame, the same latency definitions for point clouds and voice, the render pipeline and each player's representation, per-stream records for socket.io and the TCP reflector (#451, #457, #382, #434, #450, #424, #181)
- WebRTC reviewed: loss is measurable per stage in the stats records, no warnings that need no action, clean start and stop, no Editor crash on macOS (#463, #449, #442, #464, #465, #466, #461, #468)
- macOS players from the CI work again: their native libraries are inside the app bundle (cwi-dis/VR2G-nativeLibraries#3, cwi-dis/VR2G-nativeLibraries-webrtc#1)
- Various minor bugs fixed (#448)
- Changes that may need work in apps (#451, #382):
  - requires cwipc_unity from its master branch (cwi-dis/cwipc_unity#57, cwi-dis/cwipc_unity#89, cwi-dis/cwipc_unity#102; not yet a release), `nl.cwi.dis.vr2gather.nativelibraries` 0.99.9 and `nl.cwi.dis.vr2gather.nativelibraries.webrtc` 0.9.9;
  - stats records only at the end by default: set `StatisticsConfig.interval` for periodic records;
  - `latency_ms` and `latency_max_ms` have new meanings.

## [1.4.6] - 2026-11-24

- Works in both BIRP and URP projects, Porting Check warns about materials that need work (#433, #384, #365, #428)
- Cleaner lifecycle for pipelines, readers, writers and codecs; fixes stalled tiles and a second TCP reflector session in one run (#422, #421, #408)
- Broken since 1.4.0 and working again: WebRTC and Dash sessions, position recording and playback, Quest players (#425, #426, #246, #355)
- More Porting Checks (#308, #416)
- Changes that may need work in apps (#423, #246, #433, #419, #421, #428):
  - requires cwipc_unity 8.3.0, and depends on Shader Graph;
  - no longer depends on `com.unity.xr.oculus` (list it yourself if you use the Oculus XR loader) or `com.unity.textmeshpro`;
  - statistics are compiled in by default (`VRT_WITHOUT_STATS` leaves them out, `VRT_WITH_STATS` is no longer used);
  - subclasses must `override` `OnDestroy()` and call `base.OnDestroy()`;
  - `PositionTrackerConfig` is now `PositionRecorderConfig`;
  - `PilotController.fadeOutText` is removed.
- Various minor bugs fixed (#288, #400, #246)
- Known problem on macOS: Dash and WebRTC may not work (#441, #442); on Intel Macs more may not work
- CI/CD: builds players for Linux, Windows, macOS (arm64, Intel) and Meta Quest. Limited testing too (#415, #355, #416, #417)

## [1.4.5] - 2026-11-11

- VR controls work properly again: HUD, locomotion and snap turn in built players, sticks no longer move and teleport at the same time, camera button usable with the controllers (#389, #409, #385)
- Automatic reset view when the headset is put on works again, and new players start in the middle of the floor (#393, #404)
- More robust voice and point clouds: point clouds are transmitted again, received voice no longer choppy (apps with `"ignoreSynchronizer": false` in `config.json` should change it), a missing microphone or failing webcam no longer breaks the login (#377, #403, #374, #312)
- Better support for experiments: version line, HMD tracking and reset view records in the stats log, voice stats per sender, pluggable voice readers, auto-start can be cancelled with Caps Lock (#373, #392, #381, #368, #376)
- Porting Check has Fix buttons, and new checks for trigger-only interactables, activate-only buttons, old grab wiring and the player start position (#383, #404)
- Various minor bugs fixed (#375, #380, #399, #400)

## [1.4.4] - 2026-10-16

- Avatar representations are much easier to add (Setup Humanoid Avatar tool), and avatars fit the player better: right size, feet on the floor, hands aligned (#331, #332, #356, #359)
- New building blocks: a barrier that waits until all participants are ready, and head-direction gaze detection (#319, #336)
- Better support for experiments: per-session settings (`pilotconfig.json`), more stats lines, app-defined message types (#325, #335, #345, #346)
- Command-line builds for Windows, macOS and Linux; Linux players run without XR (#322, #366)
- cwipc 8.2.0 and partial URP support (#256, #333)
- Porting Check warns about scene changes that aren't coordinated between participants (#348)
- Various minor bugs fixed (#337, #338, #342, #343, #351)

## [1.4.3] - 2026-07-08

Retroactive tag: the version used for the TrolleyExperiment. `package.json` still says 1.4.2.

- `NetworkTrigger` stats lines show which participant initiated the trigger
- `ErrorManager` popups are optional (leave `myPrefab` empty)
- Audio channel-conversion warning is much less noisy

## [1.4.2] - 2026-06-18

- Self-wiring avatar swap system: `PlayerTrackingTargets` + `PlayerRepresentationWirer` (#328)
- Add `LeftHandPositionOrientation`/`RightHandPositionOrientation` intermediates for hand tracking (#328)
- Rename `Head3TransformAlsoMove` → `HeadPositionOrientation` (with `[FormerlySerializedAs]`)
- `PlayerNetworkControllerSelf`: copy tracking transforms in `Update()` so avatar tracks outside sessions

## [1.4.1] - 2026-05-29

- Changes needed for Trolley experiment
- Camera prefab fixed (#313)

## [1.4.0] - 2026-05-12

- Compatible with Unity 6000.3
- Compatible with XRI Toolkit 3.3 (#260)
- Completely new login scene, heads-up display (#259, #270, #274)
- Completely new orchestrator interface, plus single-user local sessions (#265)
- Pilot scenes are now playable in the editor, using the standalone orchestrator! (#269)
- VR Controllers are now self-documenting if the user looks at them. (#276)
- Removed a lot of now deprecated prefabs and scripts. (#272, #277)
- Limited support for hand tracking (in stead of VR controllers) (#262)
- Allow recording the users voice (#306)
- Allow disabling user movement (#305)
- Allow keyboard/mouse teleport, with alt-shift and right-click (#303)
- Limited affordance feedback on most interactables (#263)
- Editor script Tools->VR2Gather Porting Check to help with porting (#261)

## [1.3.0] - 2026-03-09

- cwipc updated to v8.0.0

## [1.2.22] - 2025-12-11

- Various fixes to lldash support
- Various other convenience fixes (#253, #254)

## [1.2.21] - 2025-11-21

- Updated lldash to 0.99.8.
- Updated cwipc tp 7.7.5.

## [1.2.20] - 2025-10-31

- Fixed HMD-pointcloud self positioning procedure. (#250)

## [1.2.19] - 2025-10-27

- Fixed issue with HMD tracking with new Unity XR package (#248)
- Fixed mannequin sizing (#249)

## [1.2.18] - 2025-10-21

- Fixed issues with lighting, got rid of Bakery
- Fixed issue with factory-created shared objects (photograps, mudballs) giving errors.

## [1.2.17] - 2025-10-19

- Unity updated to 2022.3.62

## [1.2.16] - 2025-07-23

- Updated to lldash 0.99.6, which is release candidate for 1.0 (#240)

## [1.2.15] - 2025-07-11

- Updated to lldash 0.99.1, which is API compatible with 1.0 (#240)

## [1.2.14] - 2025-07-03

- TileSelector fixed to prioritize the correct tiles (#207)
- Some helper tools added (#239)

## [1.2.13] - 2025-06-27

- Fix dash slow startup and dash shutdown (#236)
- Updated lldash (#236)
- Updated cwipc to fix playback timestamps (#237)

## [1.2.12] - 2025-06-13

- ScreenshotTool updated (#233)
- Empty scenario added, for visual quality assessment (#233)
- Microphone disabling fixed (#234)

## [1.2.11] - 2025-06-10

- lldash updated to v0.9.9, and more issues fixed.

## [1.2.10] - 2025-05-30

- lldash issues fixed (#232, #230, #231)

## [1.2.9] - 2025-05-28

- lldash updated to v0.9.8. This should fix some DASH problems (but not all)

## [1.2.8] - 2025-05-16

- Virtual hands are now "sticky" by default (#229)
- InputActions have been moved to the Samples, so they can be modified (#226)

## [1.2.7] - 2025-05-14

- Fixed config file location when running under VRTrunserver (#228)

## [1.2.6] - 2025-05-07

- Fixed config-user.json location for VRTrun-based runs (#225)

## [1.2.5] - 2025-05-01

- Allow auto-invention of usernames, rationalized auto-session (#224)

## [1.2.4] - 2025-04-18

- Cleaned up VRTLogin scene. Got rid of video, box, disabled teleportation. (#221)

## [1.2.3] - 2025-04-14

- Grabbing objects and releasing them again was broken (for at least the last year). Fixed. (#218)

## [1.2.1] - 2025-03-25

- VRTrunserver support integrated into built Windows players (#205)

## [1.2.0] - 2025-03-05

- VR2Gather_sample moved to its own repository
- cwipc updated to 7.6.0
- Built players now include native libraries needed (Windows only)
- WebRTC protocol support
- Low-Latency DASH support is being revived.

## [1.1.0] - 2024-10-31

- Preliminary WebRTC protocol support added (#166, #161, #102)
- Tile quality selector added. Decisions are probably wrong. (#182)

## [1.0.4] - 2024-10-23

- Bug fixes (#178, #189)
- Audio latency issues fixed (#144)
- PositionTracker added (#184, #191)
- Recording of point cloud raw video during session added

## [1.0.3] - 2024-06-02

- Initial view position for non-HMD use fixed (#177)

## [1.0.2] - 2024-06-02

- Skewed teleport line fixed (#175)
- Strange center-screen shape when not using HMD fixed (#135)

## [1.0.0] - 2024-05-28

- BestHTTP socketio replaced by open source package from itisnajim (#169)

## [0.9.8] - 2024-05-26

- Implemented tcpreflector transport protocol (#168)
- Implemented abstract transport protocol handlers, to enable easy addition of protocols (#150)
- Single port specified for tcp (point to point) audio transport, other ports are computed from that

## [0.9.7] - 2024-05-17

- Cleaner reaction to orchestrator disconnection (#173)
- Changed assembly names to match namespace names, at least somewhat. (#157)

## [0.9.6] - 2024-05-06

- Conversational audio handling implemented differently. (partial #144)
- In the editor there's a context menu on VRTConfig to create a config.json.

## [0.9.5] - 2024-04-19

- Usage of git-lfs rationalized. Should not affect usage (#163)
- Refactored LoginManager scene and renamed to VRTLoginManager (#164)
- Renamed and refactored voice-handling classes (#156)
- Fixed accidental clearing of user name (#152)
- Changes in LoginManager Settings panel take effect immedeately (#145)

## [0.9.4] - 2024-04-10

- Got rid of some spurious error messages
- Minor fixes to template project

## [0.9.3] - 2024-04-03

First public release.

## [0.9.2] - Unreleased

First restructuring that is ready for testing.