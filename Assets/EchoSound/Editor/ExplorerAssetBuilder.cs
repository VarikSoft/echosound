using System;
using System.IO;
using EchoSound.Characters;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace EchoSound.Editor
{
    /// <summary>Reproducible, original mesh and animation source. No downloaded game assets.</summary>
    public static class ExplorerAssetBuilder
    {
        private const string Art = "Assets/EchoSound/Art/Explorer";
        internal const string Prefab = "Assets/EchoSound/Prefabs/Player/Explorer.prefab";
        private static readonly string[] BoneNames = { "Hips", "Spine", "Chest", "Head",
            "UpperArm.L", "Forearm.L", "Hand.L", "UpperArm.R", "Forearm.R", "Hand.R",
            "Thigh.L", "Shin.L", "Foot.L", "Thigh.R", "Shin.R", "Foot.R" };
        private static Transform[] bones;
        private static Material suitMaterial;

        [MenuItem("EchoSound/Player/Rebuild explorer assets")]
        public static void Build()
        {
            Directory.CreateDirectory(Art + "/Animations");
            AssetDatabase.Refresh();
            var material = new Material(Shader.Find("EchoSound/Explorer")) { name = "Pressure suit" };
            material.SetTexture("_Grain", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/EchoSound/Art/Worker/Worker_Grain.png"));
            suitMaterial = Save(material, Art + "/Pressure suit.mat");
            var root = new GameObject("Explorer");
            try
            {
                BuildRig(root.transform);
                var body = new ExplorerMesh();
                var helmet = new ExplorerMesh();
                ExplorerMesh.Detail = GameDetail;
                try { body.Suit(); helmet.Helmet(); }
                finally { ExplorerMesh.Detail = 1f; }
                var bodyRenderer = Skin(root, "Suit", body);
                var headRenderer = Skin(root, "Helmet", helmet);
                var animator = root.AddComponent<Animator>();
                var clips = new AnimationClip[6];
                string[] names = { "Idle", "Walk", "Run", "Jump", "Fall", "Land" };
                for (int i = 0; i < clips.Length; i++) clips[i] = Clip(root.transform, names[i]);
                animator.runtimeAnimatorController = BuildController(clips, false);
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var avatar = root.AddComponent<ExplorerAvatar>();
                avatar.animator = animator;
                avatar.headRenderer = headRenderer;
                avatar.suitRenderer = bodyRenderer;
                avatar.head = bones[3];
                PrefabUtility.SaveAsPrefabAsset(root,Prefab);
                Install("Assets/EchoSound/Prefabs/Player/FirstPersonPlayer.prefab", clips);
                Install("Assets/EchoSound/Prefabs/Characters/Player.prefab", clips);
                Install("Assets/EchoSound/Prefabs/Companion/AICompanion.prefab", clips);
                BuildShowcase(clips);
                AssetDatabase.SaveAssets();
                Debug.Log("Explorer: meshes, rig, 6 clips, controllers, player integration and showcase created.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        // Game density of the round sections; the in-game suit is drawn by up to six divers at once.
        internal const float GameDetail = .55f;

        /// <summary>Rewrites only Suit.asset and Helmet.asset; rig, clips, controllers and prefabs stay as they are.</summary>
        [MenuItem("EchoSound/Player/Rebuild explorer meshes only")]
        public static void BuildMeshes()
        {
            var root = new GameObject("Explorer");
            try
            {
                BuildRig(root.transform);
                var body = new ExplorerMesh();
                var helmet = new ExplorerMesh();
                ExplorerMesh.Detail = GameDetail;
                try { body.Suit(); helmet.Helmet(); }
                finally { ExplorerMesh.Detail = 1f; }
                var suit = BakeMesh(root.transform, "Suit", body);
                var head = BakeMesh(root.transform, "Helmet", helmet);
                AssetDatabase.SaveAssets();
                Debug.Log($"Explorer meshes: suit {suit.triangles.Length / 3} triangles, helmet {head.triangles.Length / 3}.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static void BuildRig(Transform root)
        {
            bones = new Transform[BoneNames.Length];
            Bone(0, root, new Vector3(0,.935f,0));
            Bone(1, bones[0], new Vector3(0,1.05f,0));
            Bone(2, bones[1], new Vector3(0,1.26f,0));
            Bone(3, bones[2], new Vector3(0,1.535f,.026f));
            for (int side = 0; side < 2; side++)
            {
                float sign = side == 0 ? -1 : 1;
                int arm = 4 + side * 3, leg = 10 + side * 3;
                Bone(arm, bones[2], new Vector3(sign*.245f,1.395f,0));
                Bone(arm+1, bones[arm], new Vector3(sign*.245f,1.088f,0));
                Bone(arm+2, bones[arm+1], new Vector3(sign*.245f,.818f,0));
                Bone(leg, bones[0], new Vector3(sign*.116f,.91f,0));
                Bone(leg+1, bones[leg], new Vector3(sign*.116f,.5f,0));
                Bone(leg+2, bones[leg+1], new Vector3(sign*.116f,.105f,0));
            }
        }

        private static void Bone(int index, Transform parent, Vector3 position)
        {
            bones[index] = new GameObject(BoneNames[index]).transform;
            bones[index].SetParent(parent,false);
            bones[index].position=position;
        }

        private static T Save<T>(T asset,string path) where T:UnityEngine.Object
        {
            var old=AssetDatabase.LoadAssetAtPath<T>(path);
            if(old!=null) { EditorUtility.CopySerialized(asset,old); UnityEngine.Object.DestroyImmediate(asset); EditorUtility.SetDirty(old); return old; }
            AssetDatabase.CreateAsset(asset,path); return asset;
        }

        private static SkinnedMeshRenderer Skin(GameObject root,string name,ExplorerMesh geometry)
        {
            var go=new GameObject(name); go.transform.SetParent(root.transform,false);
            var mesh = BakeMesh(root.transform, name, geometry);
            var renderer=go.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh=mesh; renderer.sharedMaterial=suitMaterial; renderer.bones=bones; renderer.rootBone=bones[0];
            renderer.localBounds=new Bounds(Vector3.zero, new Vector3(2,2.6f,2));
            renderer.updateWhenOffscreen=false;
            return renderer;
        }

        private static Mesh BakeMesh(Transform root, string name, ExplorerMesh geometry)
        {
            // Rewrite the buffers in place. CopySerialized can leave a mesh's vertex data
            // at its previous size after changing topology in the editor.
            string path = Art + "/" + name + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = mesh == null;
            if (create) mesh = new Mesh { name = name };
            geometry.Bake(mesh);
            var poses=new Matrix4x4[bones.Length];
            for(int i=0;i<bones.Length;i++) poses[i]=bones[i].worldToLocalMatrix*root.transform.localToWorldMatrix;
            mesh.bindposes=poses;
            if (create) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static AnimatorController BuildController(AnimationClip[] clips, bool preview)
        {
            string path=Art+(preview?"/ExplorerPreview.controller":"/Explorer.controller");
            // Rebuild subassets in place, retaining the main controller GUID for prefab references.
            var existing=AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if(existing!=null)
            {
                existing.layers=Array.Empty<AnimatorControllerLayer>();
                existing.parameters=Array.Empty<AnimatorControllerParameter>();
                foreach(var sub in AssetDatabase.LoadAllAssetsAtPath(path)) if(sub!=existing) UnityEngine.Object.DestroyImmediate(sub,true);
            }
            var controller=existing!=null?existing:AnimatorController.CreateAnimatorControllerAtPath(path);
            if(controller.layers.Length==0) controller.AddLayer("Base Layer");
            var sm=controller.layers[0].stateMachine;
            if(preview)
            {
                for(int i=0;i<6;i++) { var state=sm.AddState(clips[i].name); state.motion=clips[i]; if(i==0) sm.defaultState=state; }
                return controller;
            }
            controller.AddParameter("Speed",AnimatorControllerParameterType.Float);
            controller.AddParameter("Grounded",AnimatorControllerParameterType.Bool);
            controller.AddParameter("Rising",AnimatorControllerParameterType.Bool);
            controller.AddParameter("Rate",AnimatorControllerParameterType.Float);
            var parameters=controller.parameters; parameters[1].defaultBool=true; parameters[3].defaultFloat=1; controller.parameters=parameters;
            var locomotion=sm.AddState("Locomotion");
            var tree=new BlendTree { name="Idle / Walk / Run",blendType=BlendTreeType.Simple1D,blendParameter="Speed",useAutomaticThresholds=false };
            AssetDatabase.AddObjectToAsset(tree,controller);
            tree.AddChild(clips[0],0); tree.AddChild(clips[1],4.5f); tree.AddChild(clips[2],7.5f);
            locomotion.motion=tree; sm.defaultState=locomotion;
            locomotion.speedParameter="Rate";
            locomotion.speedParameterActive=true;
            var jump=sm.AddState("Jump"); jump.motion=clips[3];
            var fall=sm.AddState("Fall"); fall.motion=clips[4];
            var land=sm.AddState("Land"); land.motion=clips[5];
            Transition(locomotion,jump,"Grounded",AnimatorConditionMode.IfNot,"Rising",AnimatorConditionMode.If);
            Transition(locomotion,fall,"Grounded",AnimatorConditionMode.IfNot,"Rising",AnimatorConditionMode.IfNot);
            Transition(jump,fall,"Rising",AnimatorConditionMode.IfNot);
            Transition(jump,land,"Grounded",AnimatorConditionMode.If);
            Transition(fall,land,"Grounded",AnimatorConditionMode.If);
            var recover=land.AddTransition(locomotion); recover.hasExitTime=true; recover.exitTime=.85f; recover.duration=.1f;
            Transition(land,jump,"Grounded",AnimatorConditionMode.IfNot,"Rising",AnimatorConditionMode.If);
            Transition(land,fall,"Grounded",AnimatorConditionMode.IfNot,"Rising",AnimatorConditionMode.IfNot);
            return controller;
        }

        private static void Transition(AnimatorState from,AnimatorState to,string parameter,AnimatorConditionMode mode,string second=null,AnimatorConditionMode secondMode=AnimatorConditionMode.If)
        {
            var transition=from.AddTransition(to); transition.hasExitTime=false; transition.duration=.10f;
            transition.AddCondition(mode,0,parameter); if(second!=null) transition.AddCondition(secondMode,0,second);
        }

        private static AnimationClip Clip(Transform root,string name)
        {
            float duration=name=="Idle"?3:name=="Walk"?.88f:name=="Run"?.64f:name=="Land"?.38f:.7f;
            bool loop=name=="Idle"||name=="Walk"||name=="Run"||name=="Fall";
            var clip=new AnimationClip { name=name,frameRate=30 };
            for (int b = 0; b < bones.Length; b++)
            {
                string path = AnimationUtility.CalculateTransformPath(bones[b], root);
                var rotations = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
                var height = new AnimationCurve();
                int frames = Mathf.CeilToInt(duration * clip.frameRate);
                for (int frame = 0; frame <= frames; frame++)
                {
                    float t = (float)frame / frames;
                    var rotation = Pose(name, b, t, out float bob);
                    for (int axis = 0; axis < 3; axis++)
                        rotations[axis].AddKey(t * duration, rotation[axis]);
                    if (b == 0) height.AddKey(t * duration, bones[b].localPosition.y + bob);
                }
                for (int axis = 0; axis < 3; axis++)
                    clip.SetCurve(path, typeof(Transform), "localEulerAnglesRaw." + "xyz"[axis], rotations[axis]);
                if (b == 0) clip.SetCurve(path, typeof(Transform), "m_LocalPosition.y", height);
            }
            var settings=AnimationUtility.GetAnimationClipSettings(clip); settings.loopTime=loop; settings.loopBlend=loop;
            AnimationUtility.SetAnimationClipSettings(clip,settings);
            return Save(clip,Art+"/Animations/"+name+".anim");
        }

        private static Vector3 Pose(string name, int bone, float t, out float bob)
        {
            float phase = t * 2 * Mathf.PI;
            float wave = Mathf.Sin(phase);
            int side = bone is 4 or 5 or 6 or 10 or 11 or 12 ? -1 : 1;
            float arm = -6, elbow = -30, spread = 10, thigh = -5, knee = 10, foot = 0;
            float lean = 1.5f + wave, twist = 0, sway = 0;
            bob = -.004f;
            if (name is "Walk" or "Run")
            {
                bool run = name == "Run";
                float reach = -side * wave;
                float lift = Mathf.Max(0, -side * Mathf.Cos(phase));
                thigh = -reach * (reach > 0 ? run ? 48 : 30 : run ? 26 : 20);
                knee = 6 + lift * lift * (run ? 87 : 54);
                foot = -reach * (reach > 0 ? 14 : 26) - lift * 9;
                twist = wave * (run ? 7 : 4);
                sway = Mathf.Cos(phase) * (run ? 1 : 2);
                lean = run ? 10 : 4;
                arm = reach * (run ? 36 : 24);
                elbow = (run ? -74 : -28) + Mathf.Min(0, reach) * 18;
                bob = -.008f - wave * wave * (run ? .043f : .039f);
            }
            else if (name is "Jump" or "Fall")
            {
                bool jump = name == "Jump";
                spread = jump ? 35 : 59;
                arm = -15 + side * (jump ? 18 : 8 * wave);
                elbow = -36;
                lean = jump ? -5 : 6;
                thigh = side < 0 ? -43 : -8;
                knee = (jump ? 62 : 34) + side * 8;
                foot = 18;
                bob = 0;
            }
            else if (name == "Land")
            {
                float squash = Mathf.Sin(Mathf.PI * t) * (1 - t);
                bob -= .16f * squash;
                lean += 18 * squash;
                thigh -= 38 * squash;
                knee += 76 * squash;
                arm -= 26 * squash;
                spread += 28 * squash;
            }
            else
            {
                // Brace one boot slightly forward and relax the hand opposite
                // the gauge. Leave the shoulder swing used by RaiseHand intact.
                thigh = side < 0 ? -9 : -2;
                knee = side < 0 ? 11 : 10;
                spread = side < 0 ? 10 : 8;
                arm += 2 * wave;
                elbow = (side < 0 ? -32 : -13) - wave * 2;
                if (bone == 2) return new Vector3(0, -2, -1.6f + wave*.45f);
                if (bone == 3) return new Vector3(1.5f - lean*.75f, 6 + Mathf.Sin(phase-.7f)*3, 3 - wave);
                if (bone == 6) return new Vector3(12, 17, -4);
                if (bone == 9) return new Vector3(4, -2, 2);
            }
            return bone switch
            {
                0 => new Vector3(0, twist, sway),
                1 => new Vector3(lean, -twist, -sway),
                2 => new Vector3(0, -twist, 0),
                3 => new Vector3(-lean * .75f, twist, 0),
                4 or 7 => new Vector3(arm, -side * 9, side * spread),
                5 or 8 => new Vector3(elbow, 0, -side * 4),
                6 or 9 => new Vector3(7, -side * 8, 0),
                10 or 13 => new Vector3(thigh, 0, side * 2),
                11 or 14 => new Vector3(knee, 0, 0),
                _ => new Vector3(foot - knee - thigh, side * 6, -side * 2)
            };
        }

        private static void Install(string path, AnimationClip[] clips)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                if (root.GetComponentInChildren<ExplorerAvatar>() != null) return;
                var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab), root.transform);
                var avatar = model.GetComponent<ExplorerAvatar>();
                if (root.TryGetComponent(out FirstPersonPlayer player))
                {
                    avatar.ownerCamera = player.view;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(avatar);
                    // Room Secrets uses a PlayableGraph to time footstep sounds. Keep that driver.
                    if (root.TryGetComponent(out CharacterAnimator driver))
                    {
                        var serialized = new SerializedObject(driver);
                        serialized.FindProperty("animator").objectReferenceValue = avatar.animator;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                        for (int i=0; i<clips.Length; i++) driver.SetOverride((CharacterAnimationSlot)i, clips[i]);
                        avatar.animator.runtimeAnimatorController = null;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(avatar.animator);
                        UnityEngine.Object.DestroyImmediate(root.GetComponent<FirstPersonBodyHider>());
                        UnityEngine.Object.DestroyImmediate(root.transform.Find("Worker").gameObject);
                    }
                }
                else
                {
                    // Preserve the AI's capsule collider and navigation dimensions.
                    var body = root.transform.Find("Body");
                    UnityEngine.Object.DestroyImmediate(body.GetComponent<MeshRenderer>());
                    UnityEngine.Object.DestroyImmediate(body.GetComponent<MeshFilter>());
                    UnityEngine.Object.DestroyImmediate(root.transform.Find("Visor").gameObject);
                    avatar.crewColor = CompanionSceneSetup.CompanionColour;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(avatar);
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private static void BuildShowcase(AnimationClip[] clips)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                Application.isBatchMode ? NewSceneMode.Single : NewSceneMode.Additive);
            var root=new GameObject("Explorer showcase"); UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root,scene);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab), root.transform);
            var avatar = model.GetComponent<ExplorerAvatar>();
            avatar.driveFromPlayer = false;
            avatar.animator.runtimeAnimatorController = BuildController(clips,true);
            var eye = new GameObject("Suit camera").AddComponent<Camera>();
            eye.transform.SetParent(root.transform, false);
            eye.enabled = false;
            eye.fieldOfView = 78;
            eye.nearClipPlane = .05f;
            avatar.ownerCamera = eye;
            PrefabUtility.RecordPrefabInstancePropertyModifications(avatar);
            PrefabUtility.RecordPrefabInstancePropertyModifications(avatar.animator);
            model.transform.rotation=Quaternion.Euler(0,-18,0);
            PrefabUtility.RecordPrefabInstancePropertyModifications(model.transform);
            var floor=GameObject.CreatePrimitive(PrimitiveType.Cylinder); floor.name="Display plinth"; floor.transform.SetParent(root.transform,false);
            floor.transform.localPosition=new Vector3(0,-.075f,0); floor.transform.localScale=new Vector3(2.5f,.075f,2.5f);
            floor.GetComponent<Renderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/EchoSound/Art/Worker/Worker_Rubber.mat");
            var camera=new GameObject("Showcase camera").AddComponent<Camera>(); camera.transform.SetParent(root.transform,false);
            camera.transform.position=new Vector3(.56f,1.26f,3.98f); camera.transform.LookAt(new Vector3(0,.91f,0));
            camera.fieldOfView=30; camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.035f,.052f,.065f);
            camera.nearClipPlane=.05f;
            Light(root.transform,"Key",new Vector3(35,-35,0),new Color(1,.86f,.7f),1.6f);
            Light(root.transform,"Fill",new Vector3(15,145,0),new Color(.38f,.72f,1),1.2f);
            Light(root.transform,"Rim",new Vector3(15,220,0),new Color(.42f,1,.8f),1.5f);
            var demo = root.AddComponent<ExplorerShowcase>();
            demo.diver = avatar;
            demo.partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab).GetComponent<ExplorerAvatar>();
            demo.dockPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Dry Dock.prefab");
            demo.turntable = camera;
            demo.plinth = floor;
            EditorSceneManager.SaveScene(scene,"Assets/EchoSound/Scenes/PlayerShowcase.unity");
            RenderPreview(camera,model);
            if (!Application.isBatchMode) EditorSceneManager.CloseScene(scene,true);
        }

        private static void Light(Transform parent,string name,Vector3 angles,Color color,float intensity)
        {
            var light=new GameObject(name).AddComponent<Light>(); light.transform.SetParent(parent,false);
            light.type=LightType.Directional; light.transform.rotation=Quaternion.Euler(angles); light.color=color; light.intensity=intensity;
        }

        private static void RenderPreview(Camera camera,GameObject model)
        {
            Directory.CreateDirectory("docs/player");
            var rt=new RenderTexture(1000,1000,24); var image=new Texture2D(1000,1000,TextureFormat.RGB24,false);
            var previous=RenderTexture.active;
            try
            {
                var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(Art+"/Animations/Idle.anim"); clip.SampleAnimation(model,.5f);
                camera.targetTexture=rt; camera.Render(); RenderTexture.active=rt;
                image.ReadPixels(new Rect(0,0,1000,1000),0,0); image.Apply(); File.WriteAllBytes("docs/player/explorer-preview.png",image.EncodeToPNG());
            }
            finally { camera.targetTexture=null; RenderTexture.active=previous; UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(image); }
        }

        [MenuItem("EchoSound/Open dance studio")]
        public static void OpenDanceStudio()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene("Assets/EchoSound/Scenes/DanceStudio.unity");
        }

        [MenuItem("EchoSound/Open player showcase")]
        public static void OpenShowcase()
        {
            if(EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene("Assets/EchoSound/Scenes/PlayerShowcase.unity");
        }
    }
}
