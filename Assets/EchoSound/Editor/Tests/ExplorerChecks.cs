using System;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using EchoSound.Characters;

namespace EchoSound.Editor.Tests
{
    public static class ExplorerChecks
    {
        [MenuItem("EchoSound/Checks/Validate explorer avatar")]
        public static void Validate()
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Player/Explorer.prefab");
            Require(prefab!=null,"Missing explorer prefab.");
            var instance=UnityEngine.Object.Instantiate(prefab);
            try
            {
                var avatar=instance.GetComponent<ExplorerAvatar>();
                Require(avatar!=null&&avatar.animator!=null&&avatar.head!=null&&avatar.headRenderer!=null,"Rig references must be assigned.");
                Require(avatar.suitRenderer && avatar.headRenderer != avatar.suitRenderer && !avatar.ownerCamera,
                    "The standalone diver needs independent helmet and body skins with no local camera.");
                Require(avatar.headRenderer is SkinnedMeshRenderer helmet && helmet.sharedMesh.blendShapeCount == 0,
                    "The sealed visor should have no facial animation.");
                Require(instance.GetComponentsInChildren<Collider>().Length==0,"The visual rig must not add player collisions.");
                int triangles=0;
                foreach(var skin in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    var mesh=skin.sharedMesh;
                    Require(mesh!=null&&mesh.vertexCount>0,"Skinned mesh must be persisted.");
                    Require(mesh.bindposes.Length==skin.bones.Length&&skin.bones.Length==16,"All 16 rig bones need bind poses.");
                    Require(mesh.boneWeights.Length==mesh.vertexCount,"Every vertex needs weights.");
                    Require(mesh.subMeshCount == 1 && mesh.GetSubMesh(0).vertexCount == mesh.vertexCount,
                        "A rebuilt skin must have matching index and vertex buffers.");
                    Require(mesh.colors32.Length == mesh.vertexCount, "Each suit vertex needs a finish.");
                    Require(mesh.subMeshCount==skin.sharedMaterials.Length,"Every submesh needs a material.");
                    foreach(var weight in mesh.boneWeights)
                        Require(weight.boneIndex0<skin.bones.Length&&Mathf.Approximately(weight.weight0,1),"Rigid suit panels need valid normalized weights.");
                    foreach(var material in skin.sharedMaterials)
                        Require(material && material.shader && material.shader.name == "EchoSound/Explorer"
                            && !ShaderUtil.ShaderHasError(material.shader), "Explorer shader is missing or broken.");
                    triangles+=mesh.triangles.Length/3;
                }
                foreach(string name in new[]{"Idle","Walk","Run","Jump","Fall","Land"})
                {
                    var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/"+name+".anim");
                    Require(clip!=null&&clip.length>0,"Missing or empty "+name+" clip.");
                    foreach(var binding in AnimationUtility.GetCurveBindings(clip))
                        Require(instance.transform.Find(binding.path)!=null,"Unresolved animation bone: "+binding.path);
                    Require(!clip.legacy,"Clips must be compatible with Animator.");
                }
                var walk=AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/Walk.anim");
                var foot=instance.transform.Find("Hips/Thigh.L/Shin.L/Foot.L");
                walk.SampleAnimation(instance,0); var a=foot.position;
                walk.SampleAnimation(instance,walk.length*.25f);
                Require(Vector3.Distance(a,foot.position)>.08f,"Walk must articulate the leg chain.");
                walk.SampleAnimation(instance,walk.length);
                Require(Vector3.Distance(a,foot.position)<.001f,"Walk loop must return to its start pose.");
                CheckViews(avatar);
                CheckEmotes(avatar);
                CheckFirstPersonGestures(avatar);
                CheckDanceCycles(avatar);
                CheckMovingEmotes(avatar);
                Require(!avatar.animator.applyRootMotion,"Controller owns movement; animation must remain in place.");
                var controller=avatar.animator.runtimeAnimatorController as AnimatorController;
                Require(controller!=null&&controller.layers[0].stateMachine.defaultState.name=="Locomotion","Locomotion must be the default state.");
                Debug.Log("Explorer checks PASSED: skins, 6 clips, locomotion, first person, crouch, companion and emotes. Triangles: "+triangles);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }

        private static void CheckViews(ExplorerAvatar avatar)
        {
            const string root = "Assets/EchoSound/Prefabs/";
            foreach (string path in new[] { "Player/FirstPersonPlayer", "Player/MonsterLabPlayer", "Characters/Player" })
            {
                var player = AssetDatabase.LoadAssetAtPath<GameObject>(root + path + ".prefab");
                var rigs = player.GetComponentsInChildren<ExplorerAvatar>();
                Require(rigs.Length == 1 && rigs[0].ownerCamera && rigs[0].ownerCamera == player.GetComponent<FirstPersonPlayer>().view,
                    path + " needs one avatar bound to its own camera.");
                Require(!player.GetComponent<FirstPersonBodyHider>(), path + " must keep the body visible.");
            }
            var mate = AssetDatabase.LoadAssetAtPath<GameObject>(root + "Companion/AICompanion.prefab");
            var other = mate.GetComponentInChildren<ExplorerAvatar>();
            Require(other && !other.ownerCamera && other.crewColor != avatar.crewColor && mate.GetComponentInChildren<CapsuleCollider>(),
                "The companion needs a complete, distinct suit and its original collision capsule.");

            var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/Idle.anim");
            var bones = avatar.suitRenderer.bones;
            foreach (float drop in new[] { 0, .275f, .55f })
            {
                idle.SampleAnimation(avatar.gameObject, .25f);
                avatar.PoseBody(85, drop, true);
                Require(bones[11].position.x < -.09f && bones[14].position.x > .09f, "Knees crossed while crouching.");
                foreach (int foot in new[] { 12, 15 })
                    Require(Mathf.Abs(bones[foot].position.y - .105f) < .02f, "A planted boot moved off the floor.");
                Require(bones[6].position.x < -.18f && bones[9].position.x > .18f, "Hands must leave the centre clear.");
            }
        }

        private static void CheckEmotes(ExplorerAvatar avatar)
        {
            var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/Idle.anim");
            var bones = avatar.suitRenderer.bones;
            var root = avatar.transform;
            var position = root.position;
            var rotation = root.rotation;
            var eye = new Vector3(0, 1.6f, 0);
            foreach (bool owner in new[] { false, true })
            foreach (ExplorerEmote move in Enum.GetValues(typeof(ExplorerEmote)))
            {
                if (move == ExplorerEmote.None) continue;
                bool leftHigh = false, rightHigh = false;
                float travel = 0;
                Vector3 previous = default;
                for (int i = 0; i <= 60; i++)
                {
                    float time = i / 30f;
                    idle.SampleAnimation(avatar.gameObject, .25f);
                    avatar.Emotes.Play(move, time);
                    avatar.PoseBody(0, 0, owner);
                    Vector3 left = root.InverseTransformPoint(bones[6].position);
                    Vector3 right = root.InverseTransformPoint(bones[9].position);
                    if (i > 0) travel += Vector3.Distance(previous, right);
                    previous = right;
                    Require(root.position == position && root.rotation == rotation, "Emotes must keep the player in place.");
                    Require(!owner || (Vector3.Distance(left, eye) > .23f && Vector3.Distance(right, eye) > .23f),
                        "A glove entered the camera during " + move);
                    Require(bones[12].position.y >= .099f && bones[15].position.y >= .099f, "Boot sank during " + move);
                    if (move != ExplorerEmote.SixSeven || time < .25f) continue;
                    leftHigh |= left.y > right.y + .15f;
                    rightHigh |= right.y > left.y + .15f;
                    Require(bones[6].right.y > .9f && bones[9].right.y < -.9f, "6–7 needs both palms facing up.");
                }
                Require(travel > .15f && float.IsFinite(travel), "Missing wrist motion for " + move);
                Require(move != ExplorerEmote.SixSeven || (leftHigh && rightHigh), "6–7 must alternate hands.");
            }
        }

        private static void CheckFirstPersonGestures(ExplorerAvatar avatar)
        {
            var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/Idle.anim");
            var run = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/Run.anim");
            var bones = avatar.suitRenderer.bones;
            var previous = new Quaternion[bones.Length];
            var poses = new[] { (-85f, 0f, run), (0f, 0f, idle), (18f, 0f, run), (55f, 0f, idle), (85f, .55f, idle) };
            foreach (ExplorerEmote move in Enum.GetValues(typeof(ExplorerEmote)))
            {
                if (move == ExplorerEmote.None) continue;
                foreach (var (pitch, drop, clip) in poses)
                {
                    Vector3 eye = Vector3.up * (1.6f - drop);
                    float duration = ExplorerEmotes.PreviewLength(move);
                    for (int i = 0; i <= Mathf.CeilToInt(duration * 60); i++)
                    {
                        float time = i / 60f;
                        clip.SampleAnimation(avatar.gameObject, Mathf.Repeat(time, clip.length));
                        avatar.Emotes.Play(move, time);
                        avatar.PoseBody(pitch, drop, true, drop == 0 && clip == idle ? 1 : 0);
                        Require(Vector3.Distance(bones[6].position, bones[9].position) > .13f, "Cuffs overlapped during " + move);
                        for (int j = 4; j <= 9; j++)
                        {
                            var rotation = bones[j].rotation;
                            if (i > 0) Require(Quaternion.Angle(previous[j], rotation) < 40, "First-person arm snapped during " + move);
                            previous[j] = rotation;
                            if (j != 6 && j != 9) continue;
                            Vector3 wrist = avatar.transform.InverseTransformPoint(bones[j].position);
                            Require(Vector3.Distance(wrist, eye) > .23f, "Cuff entered the visor during " + move);
                            Require(Vector3.Angle(bones[j-1].up, bones[j].up) < 52, "Wrist bent too far during " + move);
                            if (move != ExplorerEmote.SixSeven || time < .25f || pitch < 0 || pitch > 18) continue;
                            // Both palms must stay inside the 78 degree vertical field of view.
                            Vector3 palm = avatar.transform.InverseTransformPoint(bones[j].position - bones[j].up * .09f);
                            Vector3 relative = Quaternion.Euler(-pitch, 0, 0) * (palm - eye);
                            Require(Mathf.Abs(relative.y) < relative.z * .8f && Mathf.Abs(relative.x) < relative.z,
                                "A 6–7 palm left the view.");
                        }
                    }
                }
            }
        }

        private static void CheckDanceCycles(ExplorerAvatar avatar)
        {
            var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/Idle.anim");
            var bones = avatar.suitRenderer.bones;
            var previous = new Quaternion[bones.Length];
            bool clap = false, folded = false, leftKick = false, rightKick = false, leftBack = false, rightBack = false;
            foreach (var move in ExplorerEmotes.Choices)
            {
                if (!ExplorerEmotes.IsDance(move)) continue;
                float cycle = ExplorerEmotes.PreviewLength(move);
                Require(float.IsFinite(cycle) && cycle > 0, "Invalid dance cycle for " + move);
                for (int i = 0; i <= Mathf.CeilToInt(cycle * 60); i++)
                {
                    idle.SampleAnimation(avatar.gameObject, .25f);
                    avatar.Emotes.Play(move, cycle + i / 60f);
                    avatar.PoseBody(0, 0, false);
                    for (int j = 4; j <= 9; j++)
                    {
                        var rotation = bones[j].rotation;
                        if (i > 0) Require(Quaternion.Angle(previous[j], rotation) < 50, "Arm snapped during " + move);
                        previous[j] = rotation;
                    }
                    var left = avatar.transform.InverseTransformPoint(bones[6].position);
                    var right = avatar.transform.InverseTransformPoint(bones[9].position);
                    switch (move)
                    {
                        case ExplorerEmote.DefaultStep:
                            clap |= Vector3.Distance(left, right) < .13f;
                            folded |= left.x > right.x + .12f;
                            break;
                        case ExplorerEmote.TocToc:
                            leftKick |= bones[12].position.y > .4f;
                            rightKick |= bones[15].position.y > .4f;
                            break;
                        case ExplorerEmote.Floss:
                            leftBack |= left.z < -.2f && right.z > .15f;
                            rightBack |= right.z < -.2f && left.z > .15f;
                            break;
                    }
                }
            }
            Require(clap && folded, "Default Step needs a clap and folded arms.");
            Require(leftKick && rightKick, "Toc Toc must lift both boots in turn.");
            Require(leftBack && rightBack, "Floss must pass each glove behind the suit.");
        }

        private static void CheckMovingEmotes(ExplorerAvatar avatar)
        {
            var bones = avatar.suitRenderer.bones;
            foreach (string clip in new[] { "Walk", "Run" })
            {
                var stride = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/EchoSound/Art/Explorer/Animations/" + clip + ".anim");
                foreach (var move in ExplorerEmotes.Choices)
                foreach (bool owner in new[] { false, true })
                {
                    stride.SampleAnimation(avatar.gameObject, stride.length * .27f);
                    avatar.Emotes.Play(move, 0);
                    avatar.PoseBody(0, 0, owner, 0);
                    var left = bones[12].position;
                    var right = bones[15].position;
                    var wrist = bones[9].position;
                    stride.SampleAnimation(avatar.gameObject, stride.length * .27f);
                    avatar.Emotes.Play(move, .38f);
                    avatar.PoseBody(0, 0, owner, 0);
                    Require(Vector3.Distance(bones[12].position, left) < .001f && Vector3.Distance(bones[15].position, right) < .001f,
                        $"{move} changed a boot position during {clip}.");
                    Require(Vector3.Distance(bones[9].position, wrist) > .02f, $"{move} lost its gesture during {clip}.");
                }
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Explorer check: " + message);
        }
    }
}
