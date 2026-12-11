# Finding your way around the scripts

Read in this order:

1. **Generation/LevelGenerator.cs → Generate()**: the main flow: build the map, choose prefabs, place the rooms, send the event.
2. **Generation/RoomGraph.cs**: the map algorithm. `BuildConnectedRooms` adds connected rooms and `AddExtraConnections` creates loops. No GameObjects or player here.
3. **Rooms/RoomCatalog.cs → Pick()**: chooses a prefab by doorways, rotation and weight.
4. **Rooms/RoomTemplate.cs**: what a prefab knows about itself: name, size, safe Anchor and child doorways.
5. **Testing/GenerationPlayground.cs**: connects the test scene to the generator and the player.
6. **Player/FirstPersonPlayer.cs**: camera, walking, running, jumping and moving the player.
7. **Sound/SoundBus.cs**: the sound event bus: emitters send sound waves, and listeners (AI, echolocation, audio) react.
8. **VFX/EcholocationManager.cs**: the echolocation manager: listens to the sound bus, tracks active pulses and passes them to global shader parameters.

Smaller files:

| File | Purpose |
|---|---|
| Generation/GeneratedLevel.cs | Generation result: the map, the placed rooms and corridors |
| Rooms/DoorLayout.cs | The four directions, doorway flags and their rotations |
| Rooms/RoomDoor.cs | Marker for one doorway and its Gizmos |
| Rooms/RoomMarker.cs | Labelled points for future secrets, puzzles and monsters; no gameplay logic |
| Sound/SoundEvent.cs | A sound event: position, radius, loudness, type, source |
| Sound/SoundType.cs | Sound categories: footsteps, jumps, landings, terminal/camera, voice, noise |
| Sound/ISoundListener.cs | Interface for anything that hears sound (enemies, the companion) |
| Sound/SoundEmitter.cs | General component on objects such as doors, buttons and lures |
| Sound/PlayerSoundEmitter.cs | Tracks the player's footsteps, jumps and landings |
| Sound/PushToTalkVoice.cs | Local microphone while V is held, its indicator and sound events from speech |
| Sound/VoiceActivity.cs | PCM loudness and the silence threshold |
| Sound/AcousticField.cs | Sound propagation paths around walls and through openings |
| Sound/SoundListenerComponent.cs | Base listener component for monsters and the companion |
| Sound/SoundDebugVisualizer.cs | Draws sound waves in the Scene view with Gizmos |
| VFX/EcholocationConfig.cs | Wave speed, decay, grid and the colour palette per sound type |
| VFX/EcholocationEffect.cs | Full-screen post effect on the player or terminal camera, reconstructed from depth |

Other folders:

| Folder | Contents |
|---|---|
| Interaction | Objects the player and the companion use through `Interactor`, such as `Door` |
| Puzzles | Signals between puzzle parts: buttons, levers, pressure plates, lasers and door locks |
| Combat | Monsters (Stalker, Mimic), health, stamina and decoys |
| Companion | The voice companion: speech recognition, the local language model, the scene it sees and its actions |
| Characters | Character animation driven by movement |
| UI | Main and pause menus, settings, HUD and the level map |
| Testing | Test scene setups: generation, companion, Monster Lab, room secrets and others |

Room objects and inner walkways are set up in **prefabs**, not in these scripts. New variants are added to **DefaultRooms.asset**. The echolocation shaders are in `../Shaders`. Editor setup and checks are separate, in `../Editor`.
