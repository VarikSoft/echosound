# Room finish

26 of the 29 main room prefabs share an industrial finish: textured walls and floor, metal frames, panels, skirting, pipes, marked thresholds and signs. Rooms with shafts use tread plates, the secret vault uses wood and soft covering, and the ambush uses oxidised metal and grilles. Room_ContainmentDrain, Room_DrainLure and Room_RelayArchive have no MVP finish.

## Where to look

- `Scenes/RoomShowcase.unity`: room prefabs with lighting for inspecting the finish.
- `Scenes/GenerationTest.unity`: the current generator and player. Regenerate the level after changing prefabs.
- `Prefabs/Rooms`: the source rooms, edited in Prefab Mode or through Apply Overrides.

Without sound the rooms stay completely dark. The finish materials emit no light; the ordinary lighting in the showcase scene is only for inspecting the assets.

## Materials and textures

- `Materials/MVP`: ready visual materials.
- `Textures/MVP`: eight sets of seamless PNG textures: concrete, tiles, painted panels, metal tread, wood, fabric, hazard stripes and rust. Each set has a 512 × 512 albedo and normal map.
- `Shaders/EnvironmentSurface.shader`: Standard lighting with colour projected in world coordinates, so texture density stays the same when primitives are resized.
- `Geometry/MVP`: small meshes for signs. They use depth and are visible from the front, like ordinary geometry.

A material exposes Tint, Metallic, Smoothness, Normal strength and Repeats per metre. For an artistic variant, duplicate the material first: the original materials are shared by several rooms. Acoustic settings are separate, in AcousticSurface → Profile (see [Acoustic materials](Scripts/Sound/ACOUSTIC_MATERIALS.md)).

The textures and meshes were made for this project; no external asset packs were used.

## Editing a prefab

Every finished room has a **MVP Finish - visual details only** group with the wall finish, door frames, pipes, markings, signs and extra details. These are ordinary objects: move, delete, or change their meshes and materials.

The decorative details have no colliders. The main walls, floor, cover and walkways keep their original colliders. Do not put large visible decor across a route: it will not stop the player controller. If you add a new physical object, set up its Collider separately and rerun the walkway check.

Room sizes, door markers, safe spawn points and the groups for future puzzles are unchanged. Every room has a ceiling with its underside at Y = 3.75 and a collider. The Ceiling group is marked with the RoomCeiling component. To see the interior, use **Hide ceiling in Scene view** in the room's Inspector, or **EchoSound → Hide ceilings in Scene view** for all rooms. This only affects editor visibility: ceilings stay active in the game and in builds.

## Checks

After editing a room, run **EchoSound → Checks → Validate 1000 layouts** and **Validate prefab walkways**. The acoustic and echolocation checks in the same menu also cover materials.

This is the MVP art base. Further optimisation means profiling on the target device, merging small decorative meshes and compressing textures for the target platform.

For a restrained response, the materials have reduced smoothness and normal map strength. Echolocation outlines are computed from geometry depth, so fine texture detail does not strengthen the glow. Striped markings stay on the floor; vertical door inserts use plain metal.

Rooms are 18 × 18 m. Long corridors are built from two 18 m sections, and shafts are 72 m deep with a hidden bottom. Details and settings: [Level layout](LEVEL_LAYOUT.md).
