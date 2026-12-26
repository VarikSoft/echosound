# Rooms, corridors and shafts

## Dimensions

- Main rooms: **18 × 18 m**, 2.25 times the floor area of the first 12 × 12 m modules.
- Ceiling underside: **3.75 m**. Player height and speed were not changed.
- Long corridor: **two 18 m sections**, **36 m** in total between room doors. Floor width 6.4 m, doorways 4.5 m.
- Most rooms join directly: **18 m** between centres. Rare long connections: **54 m** between centres.

The catalog `Settings/DefaultRooms.asset` holds the 29 main room prefabs from `Prefabs/Rooms`. The prefabs in `Prefabs/Corridors` are used only for connections and never in the random room choice: `LongCorridor`, and `LongCorridorAmbush`, a section with an ambush.

## Rooms added with the long corridors

| Prefab | Layout |
|---|---|
| Room_MachineryHall | Machinery hall with central equipment and wide aisles around it |
| Room_StorageBays | Storage with side rows of containers and a niche for a future secret |
| Room_ObservationGallery | Spacious gallery, a bridge to the side exit and a railing at the drop |
| Room_BrokenWalkways | Offset walkways with several turns over a deep shaft |

## Generator

On **Level Generator**:

- **Catalog** holds the main rooms; Room Size is 18.
- **Corridor Prefab** is a straight corridor prefab with a RoomTemplate and North/South doorways. Its length must equal the catalog room size.
- **Corridor Modules Per Connection** is the number of sections in long connections only: 2 by default, 0–4. Without a corridor prefab, rooms join directly.
- **Long Corridor Fraction** is the target share of long connections: 0.15 by default. Other rooms join directly. 0 turns long corridors off; 1 makes every connection long. Shared grid lines and rounding make the share approximate.
- **Corridor Ambush Prefab** is an optional corridor section with an ambush, with the same footprint and doorways; **Corridor Ambush Count** sets how many sections use it (0–8).
- **Room Count** counts main rooms. Corridor sections are added on top.
- **Generate Preview / Same Seed** rebuilds the level in the editor, **Generate Next Seed** tries the next seed and **Clear Generated Rooms** removes it.

`CorridorLayout` picks the rare widened grid lines and computes room positions. Shared offsets per axis keep rooms joined and prevent overlaps. Get positions from `LevelGenerator.Layout.Position(cell)`: there is no single CellSpacing any more. The generator places sections only on the chosen long links, turned by 90°. `GeneratedLevel.Rooms` holds the main rooms and `GeneratedLevel.Corridors` the connection sections; the link graph stays separate in `RoomGraph`.

`GenerationTest.unity` uses seed **2055** with 32 main rooms, Long Corridor Fraction 0.31 and 7 ambush sections. `RoomShowcase.unity` lays out 21 of the room prefabs and a separate two-section connection.

All modules share an 18 m step. When you create a new prefab, keep the root scale at (1, 1, 1). Door markers sit at the middle of each side, 9 m from the centre. Older prefabs have their inner geometry groups scaled up; editor sizes and marker positions are checked in root coordinates.

## Ceilings and echo

**EcholocationConfig → Ceiling Visibility** sets a separate brightness for the ceiling underside: **0.12** by default. Walls and floor keep their own response. The minimum visual range of a footstep is 32 m to suit the room size; how far enemies hear it is unchanged.

To edit interiors, use **EchoSound → Hide ceilings in Scene view** (and **Show ceilings in Scene view**). This does not turn off the roof or its colliders in the game.

## Shafts

Shafts are physically **72 m** deep. Their walls are continuous, with no seam between a lit and a black part. The **EchoVoidSurface** component smoothly weakens the full surface response with depth: the fade starts 0.75 m below the rim and reaches zero at 16 m. This includes outlines and short flashes, so no bright horizontal line appears at the boundary. The bottom at 72 m stays hidden even after a strong pulse.

The bottom geometry is opaque and has a collider. In the generation test scene, falling below 24 m returns the player to the start, and **T** returns manually. This is a test reset, not a death system.

To change the transition depth, edit EchoVoidSurface in the **Continuous shaft - smooth depth fade** group: Use Depth Fade, Rim, Fade Start Depth and Fade End Depth. Rim points to the shaft rim level, so the transition follows the room's position. Without Use Depth Fade, a hidden surface keeps its full suppression.

## Mist over the shafts

Room_Bridge, Room_BrokenWalkways, Room_HeldBridge, Room_ObservationGallery, Room_PitWalkways, Room_SwingBridge and Room_Zigzag have an **AbyssMist**: soft, uneven particles rise slowly from below the rim. They have no colliders, make no sound and do not reveal the bottom. In the game the mist appears with the echo and fades with it; particles behind an opaque floor stay hidden.

The mist takes the colour of the sound pulse that reached it, from EcholocationConfig. Where pulses cross, their colours blend by strength and decay at each point. There is no constant white light. The Editor preview tint in the material is only for inspecting the mist in the editor.

The settings are on the **Abyss mist - echo revealed** child inside the Abyss group. Area sets the covered area and Particles Per Second the density. After changes, use **Apply mist settings** in the component's context menu. Preview In Editor lights the mist while previewing particles in the editor; it switches off automatically in Play mode. Material: `Materials/VFX/Abyss mist.mat`; density texture: `Textures/VFX/AbyssCloud.png`.

## Walkway supports

In the same seven rooms, the supports under the walkways reach down to 40 m. Their response fades between 0.75 and 16 m, like the shaft walls, so the lower ends disappear into the dark. The supports are ordinary editable objects inside the prefabs, under **Abyss → Deep structural supports - smooth fade**. You can move and resize the columns; the group's EchoVoidSurface sets the fade. The supports are below the floor and do not block walkways.

## Checks

- **EchoSound → Checks → Validate 1000 layouts**: connectivity and room choice.
- **Validate prefab walkways**: doorways and markers can be reached; shaft depth.
- **Validate long corridors**: number of sections, no repeated positions, and physical passage across section joints in different directions.
