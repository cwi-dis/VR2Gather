# VR2Gather - Building the application

## Building from the command line

`VRTApp-Develop/scripts/build.sh` builds a player and zips it:

```
VRTApp-Develop/scripts/build.sh            # for the current platform
VRTApp-Develop/scripts/build.sh windows    # or mac, linux; add --no-xr for a player without XR
```

- It uses the Unity CLI (`unity build`), which reads the Unity version from `ProjectSettings/ProjectVersion.txt` and finds the matching Editor. Install the CLI first, with `curl -fsSL https://unity.com/install.sh | bash` (macOS, Linux) or `irm https://unity.com/install.ps1 | iex` (Windows PowerShell). On Windows, run the script from Git Bash.
- The project must not be open in a Unity Editor while building.
- The player goes to `VRTApp-Develop/Builds/<variant>/`, the zip to `Builds/<productName>-<variant>.zip`, and the build log to `Builds/buildlog-<variant>.txt`. The variant is the operating system and architecture, as in the GitHub releases: `windows-x64`, `linux-x64` or `macos-universal` (Unity builds macOS players for both Intel and Apple silicon). Unity's debug-symbol folders (`*_DoNotShip`, `*_DontShip…`) are left out of the zip.
- Building for another platform than the one you're on needs that platform's build support module in the Editor.
- cwipc must be installed on the build machine, otherwise its native libraries aren't found.
- `--no-xr` (for example `build.sh windows --no-xr`) builds a desktop-only player without XR. The folder and zip get a `-noxr` suffix. The script then builds through `VRT.Tools.CommandLineBuild.BuildWithoutXR`, which disables the XR loaders for Standalone during the build and puts them back afterwards.
- Linux players are always built without XR: OpenXR doesn't support Linux, and with OpenXR active its build validation refuses a Linux build (issue #366). A Linux build from the Build Profiles window in the Editor still fails, unless you first disable OpenXR for Standalone in XR Plug-in Management (and enable it again afterwards).

The script is the same in every VR2Gather project: it finds the project from its own location and the app name from `productName` in the Player Settings. To use it in your own project, copy it to `scripts/build.sh` in your project folder (`VR2Gather_sample` already has it).

Before your first build, check the **Product Name** in Player Settings (`productName` in `ProjectSettings/ProjectSettings.asset`), and fix it if needed. A project copied from `VR2Gather_sample` or another app still has that project's name. It names the app and the zip, and Unity also uses it for the app's settings and log folders.

GitHub Actions (`.github/workflows/ci.yml`) builds `VRTApp-Develop` players for Linux, Windows, macOS (on an arm64 runner; the player is universal) and Android (Meta Quest) on pushes to master and on pull requests, using game-ci with cwipc installed (issue #355), and `VRTApp-Develop-URP` players for Linux only (issue #429). There is no Intel macOS build any more: Homebrew has no bottles for Intel, so installing cwipc there takes hours. A static-checks job (no Unity) checks that URP SubShaders have `PackageRequirements` and that the package's materials work in both render pipelines (issue #431). The players are kept as artifacts of the workflow run, zipped and named as in the releases. On a version tag the same workflow drafts a GitHub release with them (issue #417, see [Making a release](21-releasing.md)).

## Older notes (may be outdated)

Here is old stuff from the toplevel readme:


## Quick build instructions

- check out the repository.
- install Unity, preferably Unity Hub.
- Install prerequisites:
	- cwipc from <https://github.com/cwi-dis/cwipc>
	- (optionally) bin2dash and sub (to be provided)
	- probably more that I forgot
- open the toplevel directory in Unity.
- select `LoginManager` scene
- play

## Re-installing nuget packages

Mainly ffmpeg. Check whether newer versions are available on `nuget.org`. Do the following steps:

- Update toplevel `packages.config`
- Run `nuget restore`
- `git rm` and `git add` of the subdirectories in `Assets/packages`.

## Github Actions

- Needs a license. See <https://game.ci/docs/github/activation> for how to get one and install it.
