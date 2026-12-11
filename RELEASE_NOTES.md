# BetterFusion v0.0.1 — Campaign Story Safety, Realistic Physical Fingers & Networked Leg Grabbing

## Release Title
**BetterFusion v0.0.1 — Campaign Protection, Realistic Physical Fingers & Synchronized Leg Grabbing**

---

## 🚀 Added
- **Campaign Story-Mode Safe Despawn**: Added automatic detection for all 15 official BONELAB campaign levels (`01 - Descent` through `15 - Void/Home`). When in Story Mode, pressing "Despawn All" now strictly clears player spawn-gun props while safeguarding all level-loaded story assets, NPCs, puzzle keys, and crate spawners.
- **Realistic Physical Fingers Integration**: Fully integrated physical fingers natively into BetterFusion without any external dependencies. Includes real-time bone tracking, continuous dynamic collision detection, and synchronization with Marrow avatar swaps.
- **Anatomical Anti-Snap Finger Limits**: Added physiological angular limit constraints (`lowAngularXLimit = 0°`, knuckle flexion limited to 85°–90°, and thumb knuckle rotation clamping) that prevent fingers and thumbs from hyperextending backward, snapping joints, or bending inside out.
- **Flight & No-Clip Collision Suppression**: Automatically suppresses finger collisions when flying in Spectator Ghost Mode or using the Flying Gun (Nimbus Gun) no-clip.
- **Synchronized Grabbable Player Legs**: Attached dynamic `GenericGrip` components to player thighs, calves/shins, and feet across all networked avatars. Players can now physically grab, lift, drag, and swing other players by their legs in multiplayer.
- **Dynamic Networked Leg Physics**: When a player's leg is grabbed, the rig automatically transitions to `PhysicalLegs` and synchronizes the state across the lobby via native `PhysicsRigStateType.PHYSICAL_LEGS` packets, restoring kinematic movement once released and grounded.
- **New In-Game Settings Menus**: Added dedicated "Story Mode & Campaign Optimizer" and "Physics & Limbs" groups directly inside the Better Fusion BoneMenu/Fusion settings page.

## 🛠 Fixed
- **Fixed Story Progression Breaking on "Despawn All"**: Fixed a critical issue where executing `PooleeUtilities.DespawnAll()` in campaign levels would wipe level-loaded NPCs, enemies, doors, and progression props.
- **Fixed Physical Fingers Joint Flipping & Inversion**: Resolved joint breakages caused by `Free` joint motions and excessive 0.5 kg phalanx mass by applying realistic 20-gram mass and rigid angular clamping.
- **Fixed Spectator Mode Controller Drift**: Resolved secondary thumbstick axis retrieval for right controllers during noclip flight.

## ⚡ Performance & Optimizations
- **Campaign Multiplayer Lag Reducer**: Implemented automatic hibernation/freezing for distant idle scene props and NPCs located more than 30 meters away from all players, waking them immediately upon approach or physical interaction to eliminate SPD force calculation lag spikes.
- **Avatar Lag Reducer**: Maintained automatic mesh, cloth, and spring optimization for Quest and standalone VR headsets.
