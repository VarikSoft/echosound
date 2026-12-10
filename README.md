# EchoSound

A puzzle-extraction game in total darkness, with an AI teammate you talk to by voice.
Every sound reveals the world. Every sound can bring something closer.

**University project** · Echolocation · Voice-driven AI · Unity

[The game](#the-game) · [Your companion](#one-companion-three-roles) · [Architecture](#architecture) · [Roadmap](#roadmap) · [Development setup](#getting-started)

## The game

You are in a room you cannot see. A footstep sends a wave across the floor: walls, a doorway, something moving at the edge of the echo. Then darkness returns. Your teammate asks whether to move. Answering will make noise too.

**EchoSound is built around one dilemma: the sound that helps you survive also gives you away.** There is no permanent view of the level. Footsteps, voices, levers and impacts briefly reveal the world through echolocation, while blind enemies follow what they hear.

Venture into dangerous zones, solve puzzles together, recover artifacts and find a way out. You decide when to stay quiet, when to reveal your surroundings and when to let your partner draw attention. Escape with your finds to unlock harder zones and new tools; get caught or run out of time and lose everything collected during that run.

Your first teammate is a **local AI companion you speak to by voice**. It can explore beside you, scout ahead or guide you from a camera terminal. Later, online co-op for **2–3 players** will let humans take those roles.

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
| **AI teammate** | Talk to your partner to coordinate movement, mechanisms and distractions | The companion only knows what it can perceive |
| **Camera terminals** | Dark camera feeds reveal only what echoes illuminate; speakers create remote pulses | Pings consume recharging power, and enemies can disable cameras |

### One companion, three roles

“Wait here.” “Pull that lever.” “Is the corridor clear?” Cooperation happens through conversation. The companion responds aloud and acts on your instructions, but only knows what it can hear or what echoes and camera feeds reveal. You have to share information and work together.

| Role | Position | Responsibility |
| :--- | :--- | :--- |
| **Operator** | At a camera terminal | Watch feeds, ping speakers, warn the player and give directions |
| **Guide** | Ahead of the player | Scout, describe what it perceives and suggest a route |
| **Partner** | Alongside the player | Follow, wait, press plates, pull levers and distract enemies |

Roles can change before or during a zone. The **player can also act as operator**, directing the companion through the level. The companion follows the same sound rules as the player: its footsteps, actions and spoken replies can attract enemies.

### Cameras as a shared tool

An operator can use a camera's speaker to reveal a corridor and lure an enemy away from the team. Power limits and destructible cameras make each ping a decision.

```mermaid
sequenceDiagram
    accTitle: A camera ping opens a route
    accDescr: The player asks the AI operator to check a corridor. A camera ping reveals and attracts an enemy, giving the player a chance to move.
    participant Player as Player
    participant AI as AI operator
    participant Cam as Camera 3
    participant Enemy as Enemy

    Player->>AI: Is the corridor clear?
    AI->>Cam: Ping speaker
    Cam-->>AI: Echo reveals enemy on feed
    Cam->>Enemy: Sound attracts attention
    Enemy->>Cam: Moves toward the camera
    AI-->>Player: Go now — the route is clear
```

### Puzzles built for two

Puzzles depend on communication, timing and sound. The second agent can be your AI companion or, later, another player.

- **One lights, one moves.** One agent reveals the room and draws attention while the other crosses it.
- **Asymmetric knowledge.** A code or diagram is visible from only one position or camera and must be described to the other agent.
- **Synchronized actions.** Agents activate distant plates or levers together.
- **Decoy.** One agent lures an enemy away while the other works on a mechanism.

### Progression

Training zones introduce echolocation, stealth, puzzle interaction and companion commands. Progression unlocks harder zones and upgrades such as a larger echo radius, quieter footsteps, noise decoys, more camera power and new companion abilities.

## Architecture

The planned single-player architecture separates voice interpretation, action execution and world feedback. **The LLM chooses from a fixed command set; it never controls movement or edits the scene directly.**

```mermaid
flowchart TB
    accTitle: Planned voice companion architecture
    accDescr: Local speech recognition and fair perception feed the LLM. Game AI executes commands and TTS speaks replies. Shared sound events drive echoes, enemy hearing and perception.
    Voice["Player voice<br/>Microphone and local STT"]
    LLM["Local LLM<br/>Interpret intent and choose a command"]
    Actions["Game AI<br/>Behaviour tree and NavMesh"]
    Speech["Spoken reply<br/>Local TTS"]
    World["World interactions<br/>Puzzles, cameras and player actions"]
    Sound["Shared sound events<br/>Position, time and loudness"]
    Echo["Echolocation<br/>World and camera feeds"]
    Hearing["Enemy hearing<br/>Investigate and chase"]
    Perception["Fair perception<br/>Heard sounds and revealed objects"]

    Voice --> LLM
    Perception -.-> LLM
    LLM -->|Command| Actions
    LLM -->|Reply| Speech
    Actions --> World
    World --> Sound
    Speech --> Sound
    Sound --> Echo
    Sound --> Hearing
    Sound --> Perception
    Echo -.-> Perception
```

| Boundary | Contract |
| :--- | :--- |
| **Voice → intent** | Local STT supplies the transcript; the LLM also receives a compact description of the companion's perception |
| **Intent → action** | A behaviour tree / NavMesh executes a command from the fixed set |
| **Intent → speech** | TTS voices replies and reports, such as “Enemy in the east corridor, wait” |
| **World → perception** | Only heard sounds, echo-revealed objects and accessible camera feeds are exposed to the companion |
| **Sound → systems** | A shared event `(position, time, loudness)` drives echo rendering, enemy hearing and companion perception |

<details>
<summary><strong>Example command payloads</strong></summary>

Each object below is a separate example response:

```json
[
  { "action": "follow" },
  { "action": "go_to", "target": "pressure_plate_2" },
  { "action": "press", "target": "lever_east" },
  { "action": "ping_camera", "target": "camera_3" },
  { "action": "wait" }
]
```

</details>

<details>
<summary><strong>Planned echo rendering</strong></summary>

- `EchoManager` keeps a fixed-size array of active pulses and uploads it every frame through `Shader.SetGlobalVectorArray`.
- The shader compares each pixel's world-space distance from a pulse origin with `speed * (time - startTime)`, producing a glowing ring and fading trail.
- Gameplay systems emit sounds through the proposed `EchoManager.Emit(position, loudness)` API.
- Security cameras render into a `RenderTexture` using the same echo effect as the player's view.

</details>

<details>
<summary><strong>Later: online co-op</strong></summary>

- The host is authoritative for puzzles, enemies, cameras, loot and the AI companion.
- Lightweight sound events are synchronized; each client renders pulses locally.
- Voice chat lets humans take any role the companion fills in single-player.
- Playful hits deal no player damage but emit noise that enemies can hear.

</details>

### Technology choices

| Area | Choice | Status |
| :--- | :--- | :--- |
| Engine | Unity **6000.6.7f1**, C# | Current |
| Rendering | URP / Shader Graph echolocation | Planned |
| Language model | Bundled Qwen3.5 4B Q4_K_M + llama.cpp, GPU (Vulkan / Metal) with CPU fallback | Current (companion test scene) |
| Speech recognition | Bundled whisper.cpp + multilingual Whisper base Q5_1 + Silero VAD, CPU | Current (companion test scene) |
| Speech synthesis | Piper | Planned |
| Agent navigation | NavMesh + behaviour tree / finite state machine | Planned |
| Networking | Netcode for GameObjects or FishNet | Later · undecided |
| Voice chat | Vivox or Dissonance | Later · undecided |

The current playground needs the Unity editor above. The planned voice companion will also need a microphone and hardware capable of hosting the chosen model locally; its hardware requirements are not yet validated. Headphones are recommended for voice play.

## Roadmap

### Phase 1 · single-player with an AI companion

- [ ] Dark-room prototype: echolocation shader and `EchoManager`
- [ ] Sound-reactive enemy: hearing and chase
- [ ] Companion actions: follow, go to, press
- [ ] Voice pipeline: STT → LLM → command JSON
- [ ] Fair companion perception and TTS replies
- [ ] Camera terminals, feeds, speaker pings and power budget
- [ ] Partner, guide and operator roles, including player-as-operator
- [ ] Training zone with 2–3 basic puzzles
- [ ] Artifacts, extraction point and loss of run loot on failure
- [ ] Harder zones with two-agent puzzles
- [ ] Hub, zone unlocks and upgrades

### Phase 2 · online co-op

- [ ] Host-authoritative networking for 2–3 players
- [ ] Synced sounds, puzzles, enemies and cameras
- [ ] Voice chat between players
- [ ] Non-damaging player hits that emit noise

## Getting started

The current prototype is a **room-generation playground** with 14 editable room prefabs, seeded layouts, a first-person controller and editor checks. Echolocation, enemies, the voice companion and extraction are still planned.

1. Add this repository as a project in **Unity Hub** and open it with **Unity 6000.6.7f1**, the version recorded in [ProjectVersion.txt](ProjectSettings/ProjectVersion.txt).
2. Open **EchoSound → Open generation test**, or open [GenerationTest.unity](Assets/EchoSound/Scenes/GenerationTest.unity) directly.
3. Press **Play** to explore a generated layout.

To preview layouts outside Play mode, select **Level Generator** and use **Generate Preview / Same Seed** or **Generate Next Seed** in the Inspector.

### Controls

| Input | Action | Input | Action |
| :--- | :--- | :--- | :--- |
| `W` `A` `S` `D` | Move | Mouse | Look |
| `Shift` | Run | `Space` | Jump |
| `R` | Generate next layout with cursor captured | `T` | Respawn at the starting room |
| `Esc` | Release cursor | Fall into a pit | Automatically return to the start |

### Explore and author rooms

Open **EchoSound → Open room showcase**, or [RoomShowcase.unity](Assets/EchoSound/Scenes/RoomShowcase.unity), to inspect all 14 room prefabs: bridges, pit walkways, secret alcoves, two-agent puzzle layouts, ambush corners and a pillar room. Encounter markers describe future placements; they do not implement puzzles or enemies.

Edit geometry in [room prefabs](Assets/EchoSound/Prefabs/Rooms) and add compatible **GameObject prefab assets** to [DefaultRooms.asset](Assets/EchoSound/Settings/DefaultRooms.asset). Compatible variants require no generator changes. For code navigation, start with the [script reading guide](Assets/EchoSound/Scripts/README.md).

The generation scene contains room generation, scene lighting and a first-person player. Flashlight, artifacts, extraction, HUD and minimap are not included.

### Editor checks

Run these from the Unity menu:

| Menu item | What it checks |
| :--- | :--- |
| **EchoSound → Checks → Validate 1000 layouts** | Connectivity, deterministic generation, matching doorways and prefab rotation |
| **EchoSound → Checks → Validate prefab walkways** | Physical routes from each room's safe anchor to its doorways, including pit walkways |

### Main bunker on Windows

Run `Builds/Bunker/EchoSound.exe` and select **Start Level** or **Bunker Map → Enter Bunker**. Keep the complete `Builds/Bunker` folder together. To rebuild it, prepare the Windows AI bundle as described below, then select **EchoSound → Build → Windows bunker** in Unity.

Choose **Monster Lab** from the main menu to rehearse encounters. **1–4** select the stalker, floor mimic, ceiling mimic, or both monsters. **H** makes noise at the player, **F** toggles inspection echoes, and **T** resets the encounter. **C** selects the stalker's finisher and **X** switches its grab. Tap **Space** to escape a grab.

### AI companion playground

**Players:** open the Windows companion build folder and run `EchoSound.exe`.
The build includes the language model, speech model and native engines. No Ollama,
Python, model download, account, internet connection or dedicated GPU is required
at runtime. Keep `EchoSound_Data` beside the executable. Wait for the companion to
finish preparing, hold **V** to speak, or press **Enter** to type. **Esc** releases
the mouse and exposes Follow / Stop / Come here buttons in the chat.

**Developers / build machines:** prepare the redistributable files once:

```powershell
# Build machine only: hf CLI and Visual Studio C++ build tools/Redist files.
./Tools/Prepare-LocalAI.ps1
```

The script downloads pinned CPU binaries and model revisions, verifies archive
and model checksums, and includes upstream licenses. It copies app-local Visual
C++ runtime DLLs from the build machine's Visual Studio Redist directory; players
do not run a Visual C++ installer. Files live in `Runtime/AI`
(ignored by Git), outside Unity's asset importer. Re-run the script on a fresh
checkout or CI machine. To check a prepared bundle without network access:

```powershell
./Tools/Prepare-LocalAI.ps1 -VerifyOnly
```

**macOS developers (editor only):** install the engines with Homebrew and download
the models once:

```bash
brew install whisper.cpp llama.cpp
./Tools/Prepare-LocalAI.sh
```

The script downloads the same pinned model revisions into `Runtime/AI/models` and
verifies their checksums. In the macOS editor the game starts `whisper-server` and
`llama-server` from `/opt/homebrew/bin` or `/usr/local/bin`, with the same arguments
as on Windows. Homebrew engine versions are not pinned, so they can differ from the
Windows bundle. There is no macOS player build. Allow Unity under **System Settings →
Privacy & Security → Microphone**, or recordings stay silent. Unlike Windows, an editor
crash can leave the servers running; end them with `pkill -f 'whisper-server|llama-server'`.

1. In Unity, select **EchoSound → Create companion test scene**, then press Play.
   Existing companion components also start the bundled engines automatically.
2. For a distributable companion build, select **EchoSound → Build → Windows offline companion**.
   Output: `Builds/Windows/EchoSound.exe`. This builds the companion playground;
   it does not turn the rest of the planned game into a finished release.
3. Distribute the **whole** `Builds/Windows` folder. Build hooks verify and copy the
   AI bundle into `EchoSound_Data/StreamingAssets/AI`, including its licenses.
   Missing/corrupt bundles fail the build instead of creating an unusable release.

The language model runs on the GPU with all layers offloaded and a 4096-token context: through
Vulkan in the Windows bundle (NVIDIA, AMD and Intel drivers provide it) and through Metal in the
macOS editor. It takes about 3 GB of video memory next to the game. If the model does not start
on the GPU, for example for lack of video memory, it starts again on the CPU with at most four
threads. Speech recognition always runs on the CPU.
RAM use, response latency and gameplay FPS still depend on hardware; minimum
requirements have not been established by testing low-end computers. Windows x64
is the currently packaged platform; the macOS editor uses Homebrew engines for development,
and other platforms require their own native bundles.

Every order goes to the bundled Qwen3.5 4B together with a short description of the scene
(`Scripts/Companion/CompanionScene.cs`): the rooms the player and the companion are in, the
objects there with their state, side and distance for both of them, the neighbouring rooms
and the list of actions allowed right now. The model answers with JSON
(`Scripts/Companion/CompanionPlanner.cs`): whether the words are an order, a question or
talk, up to six actions copied from that list, and one short sentence to say. A JSON schema
limits the actions to the list, so the model cannot invent a target, and game code checks them
again before anything runs. The game matches no phrases itself. The model is instructed to
treat negated, conditional and quoted orders as talk; game code does not enforce this.
Questions and talk do not interrupt an ongoing action; a new order does.

Rooms are numbered as on the facility map (`Scripts/Companion/RoomMap.cs`). Without a room
number the companion acts only in the rooms the player and the companion are in; naming a
room (“open the door in room 5”, “idź do pokoju 3”) makes its objects available. Room numbers
are the only words game code reads itself. Doors are named by the rooms they join, such as
“door 3-4”. “Go to room N” walks through the fewest doors, opening closed ones on the way.
Escort follows the player and opens closed doors between them and in front of the player.

The planner allows 15 seconds per order (20 in Free dialogue), enough for the CPU fallback, and
asks the player to repeat on a timeout. In a December 2026 bench on an Apple M-series laptop with
the game's server arguments, Qwen3.5 4B took about 1 s per order with Metal GPU offload and
8–10 s on four CPU threads, with rare much slower outliers. The Vulkan build has not yet been
measured on Windows hardware. Speech recognition, walking and door animation take additional time.
It answered 15 of 17 English and Polish test orders as intended. This is still a small model:
unfamiliar wording can produce the wrong intent. No fine-tuning has been performed.

Press **Esc** to choose **Short replies** or **Free dialogue (slower)**, which allows two short
sentences. The **Follow me**, **Stop** and **Come here** buttons there act without the model.
The companion understands English and Polish and replies in the language of the player's
words; when the words do not tell (“stop”, a name), the speech language setting decides.
It remembers the last four exchanges, so follow-ups such as “and the other one?” keep their meaning.

Speech defaults to Polish on a Polish system and to English everywhere else. Press **Esc**
and choose **Polish / English / Auto** in the chat to change it; the choice is saved. A fixed
language avoids re-detecting the language of each short command. Recognition uses one greedy
pass without temperature retries or word timestamps. Auto accepts Polish and English: when
Whisper hears another language, which happens with short Polish phrases, the phrase is read
again in the language last heard, so Auto can take a second pass. Existing single-language
inspector settings are preserved. Replies currently
appear as text; TTS remains planned.
PTT phrases use a duration-bounded Whisper audio context with at least ten seconds
of encoder context, a small vocabulary hint and synthetic boundary padding.
Padding adds samples without waiting for extra recording time. Silence and DC recordings are
discarded before recognition. Microphone capture drains complete remaining frames
on a normal PTT release. Uncertain transcripts can still need correction, especially names.
If speech recognition fails, text input remains available. If inference fails,
the Follow me, Stop and Come here buttons still work. Engine errors are recorded in the
Unity/player log; the chat does not ask players to install developer tools.

### Offline AI checks

The [dialogue update report](Tests/Reports/2026-11-17-dialogue-v2/README.md) separates
authored conversation, generated answers, actual streamed first text and complete replies.

The [2026-11-17 acceptance report](Tests/Reports/2026-11-17/README.md) includes raw
results, latency misses and dialogue quality findings. The one-second target is
not yet met for every input.

The built-player acceptance suite measures time from submitting a complete PCM buffer
or typed order to the first complete reply or the start of an action. Navigation and
door animation completion are checked separately. It records every one-second miss.

```powershell
./Tools/Prepare-CompanionTests.ps1
python Tools/Test-Companion.py --prepare
python Tools/Test-Companion.py --build Builds/Windows
python Tools/Test-Companion.py --folder .utmp/companion-render-tests --prepare-render-from .utmp/companion-tests
python Tools/Test-Companion.py --folder .utmp/companion-render-tests --build Builds/Windows --render
```

Synthetic voices use installed Windows voices. Missing languages are listed in
`.utmp/companion-tests/coverage.json`. The suite covers clean, quieter, noisy and padded
recordings, Polish speech (Microsoft Paulina) and two English voices when available, text in both languages,
door sequences, escort, memory corrections, negation, quoted speech, silence, tones,
cancellation and disabling voice input. Results and all failures are retained in JSON
and Markdown beside the fixtures. Exit code 1 means functional failures and 2 means
the one-second target was missed. Use `--render` to retain the graphics device.
The suite confirms state assertions and a reply, with generated dialogue retained for
manual quality review. It does not establish real-microphone accuracy or low-end requirements.

- `python Tools/Benchmark-Voice.py path/to/folder --language polish` compares the
  previous auto-language pipeline with the current single-pass pipeline on the same
  local WAV files. It never captures a microphone. Synthetic fixtures measure latency
  and regressions; they do not establish accuracy for real microphones or accents.

## Team

Anton Liubetskyi · Mykhailo Kostenko · Leonid Krichevskyi · Mykyta Luchaninov

Licensed under [MIT](LICENSE).
