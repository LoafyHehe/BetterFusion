# Better Fusion
A modernized, security-hardened multiplayer mod for BONELAB built on BONELAB Fusion `0.2.1`, featuring single-DLL support for both PCVR and Meta Quest.

## Features
- **Cross-Platform Single DLL:** Automatic platform and authentication detection for PCVR (Steam / Epic Games) and Meta Quest.
- **Security & Anti-Crash Hardening:** Server/host packet validation, rate limiting, payload bounds checks, and safe error isolation against malformed or abusive packets.
- **Quest-Style Social System:** Local persistence and peer-to-peer friends list, online/lobby presence, quick lobby joining, 1-on-1 chat, voice calling, and opt-in POV/FaceTime-style calls with no external backend required.
- **UI & Hardware Enhancements:**
  - Slightly rounded button styling while preserving the classic Fusion look.
  - Configurable navigation bar docking (**Top**, **Left**, or **Right**).
  - Improved built-in keyboard hitboxes and gap protection to prevent accidental menu dismissal.
  - Real-time headset and left/right controller battery level telemetry.

## Installation & Updates
1. Download the latest release zip from the [Releases page](https://github.com/LoafyHehe/BetterFusion/releases).
2. Extract the archive so `Mods/BetterFusion.dll` goes into your BONELAB `Mods` folder and `Plugins/BetterFusionUpdater.dll` goes into your `Plugins` folder.
3. Launch BONELAB—Better Fusion will automatically detect your platform and networking layer.

## Networking & Modules
- Built around Steam and Epic/EOS networking layers with automatic detection, safe fallbacks, and manual overrides.
- Retains full compatibility with Fusion **Modules** and the **Marrow™ SDK** integration for custom maps, items, and code mods.

## Credits
- **Original BONELAB Fusion (`0.2.1`):** Created by [Lakatrazz](https://github.com/Lakatrazz/BONELAB-Fusion)
- **Better Fusion Maintainer:** [LoafyHehe](https://github.com/LoafyHehe/BetterFusion)
- **BoneLib AutoUpdater:** https://github.com/yowchap/BoneLib
- Testing/Development Credits In Game

## Licensing
- Built upon BONELAB Fusion `0.2.1`.
- The source code of [Facepunch.Steamworks](https://github.com/Facepunch/Facepunch.Steamworks) is used partially under the MIT License. The full license can be found [here](https://github.com/Facepunch/Facepunch.Steamworks/blob/master/LICENSE).
- The source code of [Steamworks.NET](https://github.com/rlabrecque/Steamworks.NET) is used partially under the MIT License. The full license can be found [here](https://github.com/rlabrecque/Steamworks.NET/blob/master/LICENSE.txt).
- The source code of [LiteNetLib](https://github.com/RevenantX/LiteNetLib) is included under the MIT License. The full license can be found [here](https://github.com/RevenantX/LiteNetLib/blob/master/LICENSE.txt).

## Disclaimer

#### THIS PROJECT IS NOT AFFILIATED WITH STRESS LEVEL ZERO OR ANY OTHER MULTIPLAYER MODS!
