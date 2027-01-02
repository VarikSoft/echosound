# EchoSound

A puzzle-extraction game in total darkness, solo or with a crew of up to six.
Every sound reveals the world. Every sound can bring something closer.

**University project** · Echolocation · Co-op · Unity

[The game](#the-game) · [Cameras](#cameras-as-a-shared-tool) · [Architecture](#architecture) · [Roadmap](#roadmap) · [Development setup](#getting-started)

## The game

You are in a room you cannot see. A footstep sends a wave across the floor: walls, a doorway, something moving at the edge of the echo. Then darkness returns. A crewmate asks over the radio whether to move. Answering will make noise too.

**EchoSound is built around one dilemma: the sound that helps you survive also gives you away.** There is no permanent view of the level. Footsteps, voices, levers and impacts briefly reveal the world through echolocation, while blind enemies follow what they hear.

Venture into dangerous zones, solve puzzles together, recover artifacts and find a way out. You decide when to stay quiet, when to reveal your surroundings and when to let a crewmate draw attention. Escape with your finds to unlock harder zones and new tools; get caught or run out of time and lose everything collected during that run.

Dive alone or in co-op over Steam or LAN with crews of **up to six divers** including the host; the dry dock has room for ten.

> EchoSound is in early development. The sections below describe the intended game; the current prototype and setup are documented [at the end](#getting-started).

### The extraction loop

```mermaid
flowchart TB
    accTitle: The extraction loop
    accDescr: Prepare at the hub, explore a zone, solve puzzles and attempt extraction. Success keeps artifacts; failure loses run loot. Both return to the hub.
    Hub["Prepare at the hub<br/>Choose a zone and assign roles"]
    Explore["Enter the dark<br/>Reveal a route and manage noise"]
    Solve["Work together<br/>Solve puzzles and collect artifacts"]
    Exit{"Extracted in time?"}
    Keep["Keep artifacts<br/>Unlock zones and upgrades"]
    Lose["Lose the run's loot<br/>Caught or out of time"]

    Hub --> Explore --> Solve --> Exit
    Exit -->|Yes| Keep
    Exit -->|No| Lose
    Keep --> Return["Return to the hub<br/>Prepare the next run"]
    Lose --> Return
```

### Core mechanics

| System | How it plays | The tradeoff |
| :--- | :--- | :--- |
| **Echolocation** | Waves briefly reveal walls, objects and characters before fading into darkness | More visibility means more noise |
| **Enemy hearing** | Blind enemies investigate footsteps, speech, mechanisms and camera pings | Every agent's actions can expose the team |
| **Camera terminals** | Dark camera feeds reveal only what echoes illuminate; speakers create remote pulses | Pings consume recharging power, and enemies can disable cameras |

### Cameras as a shared tool

A diver with the camera tablet or at the security desk can use a camera's speaker to reveal a corridor and lure an enemy away from the team. Power limits and destructible cameras make each ping a decision.

```mermaid
sequenceDiagram
    accTitle: A camera ping opens a route
    accDescr: A diver asks a crewmate at the security desk to check a corridor. A camera ping reveals and attracts an enemy, giving the player a chance to move.
    participant Player as Player
    participant AI as Crewmate at the desk
    participant Cam as Camera 3
    participant Enemy as Enemy

    Player->>AI: Is the corridor clear?
    AI->>Cam: Ping speaker
    Cam-->>AI: Echo reveals enemy on feed
    Cam->>Enemy: Sound attracts attention
    Enemy->>Cam: Moves toward the camera
    AI-->>Player: Go now — the route is clear
```

### Puzzles

Puzzles depend on timing and sound, and a diver can solve them alone. Synchronised levers is the exception: two levers far apart spring back almost at once and need two divers pulling them together. In a crew, one diver can also lure an enemy away while another works a mechanism.

### Progression

Training zones introduce echolocation, stealth and puzzle interaction. Progression unlocks harder zones and upgrades such as a larger echo radius, quieter footsteps, noise decoys and more camera power.

## Architecture

Every gameplay noise is one shared sound event `(position, time, loudness)`: footsteps, voices, mechanisms, impacts and camera pings. The same event drives echo rendering, enemy hearing and the visor HUD.

<details>
<summary><strong>Echo rendering</strong></summary>

- `EcholocationManager` keeps up to 16 active pulses and uploads them every frame as global shader arrays.
- `EcholocationEffect` reconstructs each pixel's world position from depth and compares its distance from a pulse origin with the expanding front, producing a glowing ring and fading trail.
- Gameplay systems emit sounds through `SoundBus.Emit`; the same event drives the echo, enemy hearing and the HUD.
- Planned: security cameras render into a `RenderTexture` using the same echo effect as the player's view.

</details>

<details>
<summary><strong>Co-op design</strong></summary>

- The host is authoritative for puzzles, enemies, doors, vent grates, loot and the security office lock.
- Lightweight sound events are synchronized; each client renders pulses locally.
- Proximity voice and the crew radio let divers split up: one at the security desk, others in the rooms.
- Playful hits deal no player damage but emit noise that enemies can hear.

</details>

### Technology choices

| Area | Choice | Status |
| :--- | :--- | :--- |
| Engine | Unity **6000.6.7f1**, C# | Current |
| Rendering | Built-in Render Pipeline, custom echolocation shaders and camera effect | Current |
| Agent navigation | NavMesh; state machines for enemies | Current |
| Networking | Steam lobbies and Steam Datagram Relay, direct TCP for LAN | Up to six divers including the host |
| Voice chat | Spatial push-to-talk, PCM16 over the active session transport | Current |

The current playground needs the Unity editor above. Headphones are recommended for voice play.

## Roadmap

### Phase 1 · single-player

- [x] Dark-room prototype: echolocation shader and `EcholocationManager`
- [x] Sound-reactive enemy: hearing and chase
- [x] Camera terminals, feeds, speaker pings and power budget
- [ ] Training zone with 2–3 basic puzzles
- [x] Artifacts, extraction point and loss of run loot on failure
- [x] Dry dock, equipment upgrades and suit colours
- [x] Zone unlocks

### Phase 2 · online co-op

- [ ] Host-authoritative networking for up to 10 players (up to six over Steam and LAN today)
- [ ] Synced sounds, puzzles, enemies and cameras (all but cameras are synced)
- [x] Voice chat between players
- [ ] Non-damaging player hits that emit noise

## Getting started

The **room-generation playground** has a lift station, 34 Pelagic room designs, two corridor variants, seeded layouts, first-person echolocation, roaming enemies and doorway ambushes. Seed `2055` starts with 32 rooms including the lift.

1. Add this repository as a project in **Unity Hub** and open it with **Unity 6000.6.7f1**, the version recorded in [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt).
2. Open **EchoSound → Open generation test**, or open [GenerationTest.unity](Assets/EchoSound/Scenes/GenerationTest.unity) directly.
3. Press **Play** to board the dry dock. Enter the central lift, press **E**, select a depth and confirm the descent.

To preview layouts outside Play mode, select **Level Generator** and use **Generate Preview / Same Seed** or **Generate Next Seed** in the Inspector.

Open [MainMenu.unity](Assets/EchoSound/Scenes/MainMenu.unity) for the full menu flow. Choose **Enter dry dock** in the [main menu](docs/readme/main-menu.png). Double-click the [UI Toolkit screens](Assets/EchoSound/UI) to edit them in UI Builder. See the [screen and map editing guide](docs/UI.md).

For your first descent, choose **Training dive** in the lift. The two-room practice chamber has no enemies or traps. Follow the suit prompts to try walking echoes, crouching, a thrown decoy, the map and salvage collection. Return the 25-credit practice item to the bin and board the lift within 120 seconds of picking it up. Training is repeatable and records completion without changing your bank or your next expedition's seed.

### Before a dive

![Dry dock observation hall with the sonar console and three deep-sea windows](docs/readme/dry-dock-hub.png)

Watch [the giant in the distance](docs/readme/eye.mp4) or the [25-second interface tour](docs/readme/interface.mp4) for previews without the scare. The [Play mode walkthrough](docs/readme/hub-tour.mp4) and [encounter at the glass](docs/readme/at-the-glass.mp4) include a sudden impact and a loud sound around 0:08. These staged captures use in-game sounds mixed to picture. The interface tour and walkthrough use test credits and two local diver models to demonstrate overlapping echoes. They skip the salvage hunt.

Stand about five metres from the middle window and look above the submarine. A [large eye](docs/readme/drifter.png) passes behind the mast about once every 47 seconds. Walk sideways and watch the pupil turn. Coming closer to the glass can trigger a separate encounter at any of the three windows.

You arrive facing the [wreck of a survey submarine](docs/readme/portholes.png). Walk up to any of the three windows and watch the water for a few seconds. The [side windows](docs/readme/outrigger.png) look out over the perimeter lights. Look at the [sonar screen](docs/readme/sonar.png) to the left of the central window. Press **E** to ping the water. Fixed returns mark the wreck and the two pylons. Watch for a moving red contact. The lift is behind you. Follow the direction on your contract as you move around the hall. At each station, press **E** or click to interact.

- **Supply** on the left sells [permanent gear](docs/readme/salvage-pack.png) for banked credits. A 60 cr pouch adds one decoy, a 90 cr hydrophone extends beacon detection from 12 to 20 metres, a 120 cr reserve cell adds 25 stamina and a 150 cr salvage pack lets you carry a second item.
- **Lockers** on the right opens the [suit fitting room](docs/readme/locker.png). Rotate the diver and try any of ten colours for free. The **Echo** strip previews the colour of your sound waves. Four are available immediately. Use **Equip** or **Buy & equip** to save a choice. Gear and colours persist locally across dives.
- Ten numbered lockers correspond to ten spawn points and readiness slots. The local player starts ready. The lift waits for every occupied slot. Only solo play is connected today.

Enter the cabin and press **E** or **M** to [choose your depth](docs/readme/lift-map.png). Each sector has its own layout seed and enemy settings. Room counts stay the same. Select **Seal lift & descend** to start the ride or **Back** to stay in the dock. The level is generated during the ride. Once you step out in [room 01](docs/readme/lift-locked.png), the doors lock. Turn around and use the echoes of your footsteps to find **Sector Access**.

Before descending, you can accept a **Deep recovery** contract in the lift. The target is a designated salvage item in one of the farthest rooms, marked in violet on the map. The standard quota still applies, and the optional bonus (50 credits on B1, increasing to 175 on B6) is secured only if you deliver the target and successfully extract.

New crews begin with access to B1. Completing an extraction unlocks the next sector. The lift chart marks cleared sectors, and finishing all six records the expedition's completion. Failed dives and training do not unlock sectors. Progress is saved locally, and older profiles retain access to their previously selected depth.

### Co-op expeditions

Launch from Steam, select **Co-op → Steam → Host crew**, then open the lift panel to invite friends or copy the lobby code. Friends can accept through Steam or enter the code in **Co-op → Steam → Join crew**. For a direct local connection, select **Co-op → Local network** and use the IP and port from the host's lift panel (default 7777). On the same PC, use `127.0.0.1` for the second instance. The host can start safe practice or select an unlocked patrol sector B1–B6 once at least two divers are ready.

The shared drill contains three rooms and two salvage items and does not award credits. Patrols use the full room catalog with shared puzzle mechanisms, traps and one to six creatures depending on depth. From B2, a mimic can borrow a diver's appearance and play a lure. Tap **Space** repeatedly to break a monster's grip. Each participant can carry one item. Successful patrol cargo is divided among the crew, and a completed sector unlocks the next one in each player's campaign if available. The host returns the group to the dock.

At zero health a diver collapses and drops their cargo. With empty hands, look at the injured diver and hold **F** while backing away to drag them to cover. Hold **E** for about 2.5 seconds to revive them with 40% health. The crew loses the patrol if everyone is down or if a diver bleeds out after 25 seconds. Every diver must be on their feet for extraction.

Hold **V** to transmit spatial voice to nearby crew. Walls and closed geometry muffle the audio. Voice, footsteps, jumps and decoy impacts create shared echoes. Select the input device in Settings and mute individual teammates at the dock lockers. LAN mimics use prerecorded game lines. Internet matchmaking remains a future milestone.

The blue salvage marker identifies a pressure case. Two divers click opposite handles, walk it to bin 01, and unload it once for 85 credits. Either diver can let go with **Q**. The case drops with an audible echo if the crew loses its grip.

In the dark, even your gloves disappear between pulses. Your steps, jumps, landings and voice reveal nearby surfaces and divers in [the colour of your suit](docs/readme/lift-echo.png). The waveform on your visor tracks the noise you make. [Two divers making noise together](docs/readme/crew-waves.mp4) send out separate waves. Enemies and machinery keep their own sound colours.

### Recover equipment and specimens

The [salvage catalogue](docs/readme/salvage.png) shows 12 ordinary finds and six puzzle rewards. Look for hydrophones in the listening rooms, fan coral on the reef and tape reels in the archive. Every puzzle has a signature prize. Dispatch holds a black box, Choir a tuning fork and Moon register a tide clock.

Open the [facility map](docs/readme/salvage-map.png) with **M**. Amber diamonds mark ordinary finds worth 25–55 credits. Teal diamonds mark puzzle rewards worth 65–95 credits. Listen for a higher chime and solve the room's puzzle to claim the item. More doors between you and the entrance mean a higher payout.

Follow the chimes and aim at an item to check its name, price and weight. **Left-click** within 2.7 m to pick it up. The diver holds a [2 kg radio](docs/readme/salvage-radio.png) in one hand and uses both hands for a [5 kg gauge](docs/readme/salvage-gauge.png) or an [8 kg propeller](docs/readme/salvage-propeller-grip.png). Look down to shift the load to your right and check your footing.

You can carry one item at a time. With the salvage pack, picking up a second item moves the first to your back. Total weight slows you down and makes sprinting cost more stamina. Press **Q** to put the item in your hands on clear ground. Heavier objects make more noise when dropped.

Follow the amber route to **room 01** and **left-click the [bin to the right of the lift](docs/readme/cargo-bin.png)** to unload both slots. As soon as carried and delivered items together reach **100 credits**, the alarm reveals your position and starts a single **75-second** countdown. Dropping an item keeps the timer running. The map stays live and pause stops the clock.

The lift opens once the bin holds the quota. Unload any extras and step inside the cabin before time runs out. Only a successful extraction pays out. A fall or **T** returns carried items to their source rooms and leaves deliveries intact. Death, timeout, abandoning a run or regenerating the floor forfeits the whole haul. On success, **Ride to dry dock** brings you back in the lift with the next layout ready for your next descent. On failure, **Regroup at dock** keeps the same seed.

For a shorter test, change **Quota** or **Escape Seconds** on **Level Generator → Extraction Mission** in GenerationTest. Small layouts cap the quota at the total available value.

### Controls

| Input | Action | Input | Action |
| :--- | :--- | :--- | :--- |
| `W` `A` `S` `D` | Move | Mouse | Look |
| `Shift` | Run | `Space` | Jump |
| `Ctrl` | Crouch and sneak | `G` or right click | Throw keys |
| Left click | Use an object, pick up salvage or unload at the bin | `Q` | Put down the item in hand |
| `R` | Generate the next layout and reset deliveries | `T` or fall into a pit | Respawn and return carried items to their rooms |
| `Esc` | Pause, resume or go back | `V` | Hold to speak |
| `M` | Toggle facility map | Mouse wheel | Zoom the open map |
| Tap `B` | Play or stop the selected emote | Hold `B` | Open the emote menu, scroll to choose and release to play |

Tap **B** for **6–7** in the dock or during a mission. Hold **B** to open the [emote menu](docs/player/emote-menu.png). The last choice becomes your shortcut. You can choose and perform gestures while walking or running. The legs follow your stride and return to the dance when you stop. Using your hands interrupts the gesture.

A sudden strike makes the diver flinch. Put some distance between yourself and the attacker or break free from a grab to see the diver wipe the visor and breathe out. You can keep running and looking around during both reactions.

### Rehearse a trap or doorway encounter

Open **EchoSound → Open tentacle test** and press **Play**. Pick a number on the top row, then walk forward. Press `T` to retry. If you get grabbed, tap `Space` seven times to break free.

| Key | Encounter | How to pass |
| :--- | :--- | :--- |
| `1` | Corridor tentacle | You have 3.1 seconds to escape, even inside the vent. If time runs out, the tentacle deals 40 damage and releases you. |
| `2` | Drain room | Tap `Space` to escape or use the cutoff lever to disable the trap. |
| `5` | Stalker behind the doorframe | Sneak past or throw keys to one side to draw it out. |
| `6` | Ceiling maw | Duck at the hiss before the arms pull you up. |
| `7` | Iron bloom | Jump over the pressure plate or walk around its rim. |
| `8` | Counterweight | Crouch through both swings. |
| `9` | Twin coils | Duck or back away from the grates. |
| `0` | Resonator | Walk quietly. Sprinting, landing, voice and impacts wake the speakers. |

In **GenerationTest**, B1 starts with a single stalker in the farthest eligible room. B2 adds a mimic, then each deeper sector adds one stalker, up to six monsters on B6. Guards come from that same group. Patrols stay local on B1 and B2 until they hear a disturbance. The lift and its first exit stay clear of doorway ambushes.

The layout seed determines which doors are guarded. **Doorway Budget** on **Generation Playground** limits doorway encounters further. Set it to zero to disable them. B1 also disables corridor ambushes. Traps built into room prefabs are separate.

### Watch animations from outside the suit

Choose **EchoSound → Open dance studio** or open [DanceStudio.unity](Assets/EchoSound/Scenes/DanceStudio.unity) and press **Play**. The [studio](docs/player/dance-studio.png) starts with Default Step. Pick a move with **1–7** or the arrow keys. Switch between **Idle**, **Walk** and **Run** to compare dance footwork with a moving gesture.

Choose **Front**, **Side**, **Back** or **Orbit**. Drag with the right mouse button to look around the diver and scroll to zoom. **R** resets the camera and **H** hides the controls. Press **Space** to pause or resume, drag the timeline to inspect a pose and press **S** to cycle between full, half and quarter speed.

### Preview the diving suit

[Full suit](docs/player/explorer-preview.png) · [Visor](docs/player/visor.png) · [First person](docs/player/first-person.png) · [Crew in the dock](docs/player/crew-view.png) · [Echo response](docs/player/echo-view.png) · [Play mode video](docs/player/crew-echo.mp4)

Open **EchoSound → Open player showcase** and enter Play mode. **1–6** select animations and **Space** pauses rotation. Press **F** to see your gloves and a second diver in the dry dock. Hold the right mouse button and drag down to see the harness, wrist display and boots. **C** toggles the crouch in this preview. In a mission, hold **Ctrl** to crouch.

[Watch from inside the suit](docs/player/first-person-emotes.mp4) · [Watch from the studio](docs/player/emotes.mp4)

In the showcase, press **2** or **3** to preview a walk or run with a gesture. Use **B** for the selected move (initially 6–7), **7** for Default Step, **8** for Toc Toc and **9** for Floss. Repeat a dance key to stop. **Z** waves, **X** wipes the visor and **R** flinches. The second diver mirrors the selected move in the first-person preview. The two views share the same timing. The wearer's hands follow shorter arcs to keep gestures visible as you look around.

In first person, **E** switches between dock lighting and echolocation. In echo mode, press **Space** for your own footstep and **Left Shift + Space** to hear the second diver step. Watch the pulse sweep across both suits. When it fades, the divers and your gloves disappear.

[Explorer.prefab](Assets/EchoSound/Prefabs/Player/Explorer.prefab) is the shared visual rig. A player binds its own camera. For another diver, parent the rig to its moving root, leave the camera empty and call `SetCrewColor` for the identifying stripes. The rig reads motion without adding another input controller, microphone or collider. Use **EchoSound → Checks → Validate explorer avatar** to check both views.

### Explore and author rooms

Choose **EchoSound → Open room showcase** or open [RoomShowcase.unity](Assets/EchoSound/Scenes/RoomShowcase.unity). Enter Play mode to inspect all 34 rooms and both corridors. Use **←** and **→** to switch rooms, drag with the left mouse button to look around and press **Space** to alternate between full color and walking echoes. See the [room art guide](Assets/EchoSound/ROOM_ART.md) for the Blender kit, materials and export workflow.

Edit geometry in [Pelagic prefabs](Assets/EchoSound/Prefabs/Pelagic) and add compatible **GameObject prefab assets** to [DefaultRooms.asset](Assets/EchoSound/Settings/DefaultRooms.asset). The generator takes Aqueduct and Siphon directly as corridor references. [ServiceRooms.asset](Assets/EchoSound/Settings/ServiceRooms.asset) preserves the previous catalog. For code navigation, start with the [script reading guide](Assets/EchoSound/Scripts/README.md).

### Editor checks

Run these from the Unity menu:

| Menu item | What it checks |
| :--- | :--- |
| **EchoSound → Checks → Validate 1000 layouts** | Connectivity, deterministic generation, matching doorways and prefab rotation |
| **EchoSound → Checks → Validate extraction** | Salvage meshes, themed rewards, placement, quota, countdown, payout, failure states and UI bindings |
| **EchoSound → Checks → Validate dry dock** | Crew seats and readiness, lift, dock meshes, UI bindings and extraction checks |
| **EchoSound → Checks → Validate prefab walkways** | Safe starting positions and entry routes, then all doorways and markers with puzzle mechanisms open |

### Main bunker on Windows

Run `Builds/Bunker/EchoSound.exe` and select **Enter dry dock**. Keep the complete `Builds/Bunker` folder together. To rebuild it, select **EchoSound → Build → Windows bunker** in Unity.

Choose **Monster Lab** from the main menu to rehearse encounters. **1–4** select the stalker, floor mimic, ceiling mimic, or both monsters. **5** starts a longer approach in darkness and **6** places the mimic on a wall. **H** makes noise at the player, **F** toggles inspection echoes, and **T** resets the encounter. **C** selects the stalker's finisher and **X** switches its grab. Tap **Space** to escape a grab.

Try **2** and watch the other diver. The mimic borrows your suit colours, waves and calls out. Hold **V** for a short phrase and release it nearby to hear your own voice come back. The mimic decides once per encounter whether to attack. It may just walk away. Press **T** to try again.

Try turning away after the call, then repeat the encounter while watching the diver. A wet snap and a red pulse warn you when the disguise breaks. Get behind cover for 1.25 seconds to shake it. After revealing itself it gives chase for up to five seconds. A missed lunge or an escape ends the attack. It needs a 20-second break and at least 3.5 seconds out of contact to try again.

In **1**, make a noise and listen for the stalker to stop and click. During that pause you can throw keys to send it rushing towards the impact. If it finds nothing there, stay quiet while it listens again.

## Team

Anton Liubetskyi · Mykhailo Kostenko · Leonid Krichevskyi · Mykyta Luchaninov

Licensed under [MIT](LICENSE).
