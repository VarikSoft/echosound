"""Use -- Pelagic for rooms, -- Thresholds for traps, -- DryDock for the hub or omit for ServiceLevel."""

import math
import sys
from pathlib import Path

import bpy
from mathutils import Matrix


if not bpy.app.background:
    raise RuntimeError("Run this exporter with blender --background --python export.py")

collections = {"ServiceLevel": "Service level", "Thresholds": "Thresholds", "Pelagic": "Pelagic", "DryDock": "Dry Dock"}
args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
if args and (len(args) != 1 or args[0] not in collections):
    raise ValueError("Select one kit with -- Pelagic, -- Thresholds, -- DryDock or -- ServiceLevel")
name = args[0] if args else "ServiceLevel"
folder = Path(__file__).resolve().parent
target = folder.parents[1] / "Assets/EchoSound/Geometry" / f"{name}.fbx"
bpy.ops.wm.open_mainfile(filepath=str(folder / f"{name}.blend"))

# Only the disposable background session is changed. The .blend keeps its
# inspection layout, material slots, and original object-space coordinates.
kit = bpy.data.collections[collections[name]]
bpy.ops.object.select_all(action="DESELECT")
for obj in kit.objects:
    if obj.type != "MESH":
        continue
    if "Finish" not in obj.data.uv_layers or "Pigment" not in obj.data.color_attributes:
        raise ValueError(f"{obj.name} needs Finish UVs and Pigment vertex colors")
    if obj.data.users > 1:
        raise ValueError(f"Make {obj.name} single-user before exporting")
    obj.select_set(True)
    obj.location = (0, 0, 0)
    obj.data.transform(Matrix.Rotation(math.pi, 4, "Z"))
    obj.data.materials.clear()

if not bpy.context.selected_objects:
    raise RuntimeError("No visible meshes to export")

result = bpy.ops.export_scene.fbx(
    filepath=str(target),
    use_selection=True,
    object_types={"MESH"},
    bake_space_transform=True,
    apply_scale_options="FBX_SCALE_ALL",
    axis_forward="-Z",
    axis_up="Y",
    use_triangles=True,
    bake_anim=False,
    colors_type="SRGB",
    add_leaf_bones=False,
)
if "FINISHED" not in result:
    raise RuntimeError(f"Could not export {target}")
