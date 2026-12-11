# Acoustic materials for walls and floors

The profiles are in `Assets/EchoSound/Settings/Acoustics`. They are independent of the visual Material, so the look can change without changing the acoustics.

| Profile | Reflection | Extra damping per metre | Visual trail length | Contact loudness |
|---|---:|---:|---:|---:|
| Metal | 0.95 | 0.005 | 1.0 | 1.25 |
| Concrete | 0.65 | 0.025 | 0.7 | 1.0 |
| Wood | 0.40 | 0.06 | 0.5 | 0.75 |
| Soft | 0.12 | 0.30 | 0.2 | 0.25 |

These are gameplay settings, not measured physical coefficients of real building materials.

## Assigning in the editor

1. Open the room prefab.
2. Add **AcousticSurface** to a wall, a floor, or the parent object of a group of surfaces.
3. Assign an AcousticMaterial in the **Profile** field.
4. A floor can use a different profile on a child object. The nearest component up the hierarchy decides the surface material.

Create a new profile with **Create → EchoSound → Acoustic material**. Reflections and contact sounds need a Collider; the visual response needs a Renderer.

Profiles are used in Room_SecretVault (wooden walls, soft floor), Room_Ambush (metal walls and floor), Room_Corner, Room_Straight, Room_PumpStation, Room_ContainmentDrain, Room_DrainLure, Room_RelayArchive and the LongCorridorAmbush corridor. The other 21 room prefabs have no AcousticSurface: they use the plain propagation and normal footstep loudness.

Without the component, the old behaviour stays: the usual visual response, contact loudness 1 and no extra reflection events. A disabled nearest component also gives a neutral surface.

## What the settings change

- **Reflection**: how much pressure the reflected signal keeps, and how strong the surface's visual response is.
- **Reflection Damping**: extra exponential damping of the reflection with path length.
- **Echo Persistence**: how long the trail and the short surface response last in echolocation. To keep the room's shape readable, the visual length never drops below 35% of normal; higher values apply directly. It does not change when the physical signal arrives.
- **Contact Loudness**: multiplies the loudness of footsteps, jumps, landings and impacts on this surface. It does not affect someone else's speech or a distant source.

Direct sound and the reflection are computed separately. A soft wall absorbs reflected energy but does not weaken the direct signal travelling through the air past it. Propagation around obstacles stays in AcousticField.

## Comparison scene

Open **EchoSound → Open acoustic material test** or `Assets/EchoSound/Scenes/AcousticMaterialsTest.unity`.

Four identical sections have walls and floors with different profiles. **E** releases identical pulses in all of them at once, and **F** switches between echolocation and the normal view. Walking and running show the difference in footstep strength. Player controls are unchanged.

The comparison scene keeps all four profiles side by side. After changing a room prefab, regenerate the level to update its instances.

## How the player tells materials apart in the dark

Without a sound pulse, surfaces and hints stay completely hidden. A material never gets constant lighting.

During an echo, only the floor shows a characteristic pattern. Walls, ceilings and tall objects have no hatching:

- **Metal**: cold diagonal stripes.
- **Concrete**: grey grainy texture.
- **Wood**: warm lengthwise grain.
- **Soft covering**: green mesh texture that fades quickly.

Looking at a revealed special surface from up to 5 metres away shows a short label with the material's name and behaviour. It stays hidden before the wave arrives, after it fades, behind an obstacle and in the normal view. Ordinary rooms show no material hints.

**Kind**, **Display Name**, **Player Hint** and **Hint Strength** are set on the AcousticMaterial. The **AcousticMaterialReadout** component is in `Scripts/UI` and sits on the camera of the player prefab. **Show Material Name** turns the labels off while keeping the response pattern.

## Parts of the code

- **AcousticMaterial**: only the profile settings.
- **AcousticSurface**: assigns a profile to geometry and sets the surface shader parameters.
- **AcousticReflections**: the first mirror bounce and the free-path check.
- **SoundBus**: delivers the direct signal and the delayed reflection to listeners.
- **AcousticSurfaceBuffer** in VFX: a per-camera map of how visible surfaces respond. It keeps the original visual materials.
- **AcousticComparison** in Testing: only the comparison scene's keys.

In `ISoundListener.OnSoundHeard`, a reflection is marked with `SoundEvent.IsReflection`. Source, origin, Timestamp and Tag are kept. The reflection's intensity is already reduced, and the distance passed is the path length via the reflecting surface. Reflections are not re-emitted through Emit, so events never multiply recursively.

## Model limits

Only the strongest first-order reflection found is computed: up to 54 search rays and 16 surfaces per sound. Flat faces of BoxCollider and convex MeshCollider are supported. This is an approximation: it can miss a small surface and does not model multiple reverberation, frequency absorption, sound passing through walls or DSP effects on AudioSource. Materials affect gameplay sound events and visual echolocation; no audio clips or audible reverberation were added.

The visual wave stays the original sphere; materials change how surfaces respond. Listeners receive the physical reflected signal separately, at 343 m/s. The visual speed comes from the existing echolocation settings.

## Checks

**EchoSound → Checks → Validate acoustic materials** checks walls, floors, damping and delayed delivery of reflections. The batch method `EchoSound.Editor.Tests.AcousticMaterialChecks.RunBatch` also runs the existing sound system checks and a GPU comparison of response strength and length on two identical surfaces. Run the batch method in a separate copy of the project: it creates test scenes and quits Unity when done.

EcholocationConfig has Minimum Footstep Visual Radius (32 m) and Minimum Footstep Visual Intensity (0.85) for footsteps. They help reveal an 18 × 18 m room from its entrance, including a quiet step on a soft floor. These are visual minimums only: the SoundEvent and how far enemies hear it are not boosted. A faint surface fill and a longer trail help read the shape of walls and ceilings; without a pulse the room stays fully dark.

Ceiling Visibility (0.12 by default) dims the ceiling's response separately from the walls. The EchoVoidSurface component on the lower part of shafts keeps them from being revealed even by a strong pulse.
