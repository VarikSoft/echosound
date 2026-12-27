using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using EchoSound.Sound;

namespace EchoSound.VFX
{
    /// <summary>Per-camera response map; acoustic profiles do not replace visual materials.</summary>
    internal sealed class AcousticSurfaceBuffer : IDisposable
    {
        private readonly Camera camera;
        private readonly Plane[] frustum = new Plane[6];
        private readonly List<Material> slots = new List<Material>(4);
        private readonly CommandBuffer commands;
        private readonly Material material;
        private RenderTexture texture;
        public Texture Texture => texture != null ? (Texture)texture : Texture2D.whiteTexture;

        public AcousticSurfaceBuffer(Camera owner)
        {
            camera = owner;
            var shader = Resources.Load<Shader>("AcousticResponse");
            if (shader == null || !shader.isSupported) return;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            commands = new CommandBuffer { name = "EchoSound acoustic surface response" };
            camera.AddCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, commands);
        }

        public void Prepare(Renderer heldItem)
        {
            if (commands == null) return;
            int width = Mathf.Max(1, camera.pixelWidth), height = Mathf.Max(1, camera.pixelHeight);
            if (texture == null || texture.width != width || texture.height != height)
            {
                if (texture != null) { texture.Release(); UnityEngine.Object.DestroyImmediate(texture); }
                texture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                { name = "Acoustic response", filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                texture.Create();
            }
            commands.Clear();
            // The acoustic pass explicitly submits draws, including distant rooms.
            GeometryUtility.CalculateFrustumPlanes(camera, frustum);
            commands.SetRenderTarget(texture);
            commands.ClearRenderTarget(false, true, new Color(1, 1, 0, 0));
            commands.SetGlobalVector("_EchoAbyssFade", Vector4.zero);
            foreach (AcousticSurface surface in AcousticSurface.Active)
            {
                if (surface == null || !surface.isActiveAndEnabled || surface.profile == null) continue;
                var profile = surface.profile;
                commands.SetGlobalVector("_AcousticDrawResponse", new Vector4(Mathf.Clamp01(profile.reflection),
                    Mathf.Clamp(profile.echoPersistence, 0.05f, 1), (int)profile.kind / 10f, Mathf.Clamp01(profile.hintStrength)));
                foreach (Renderer renderer in surface.Renderers)
                {
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    // Culled rooms and unlit surfaces are black in the composite: their response is never read.
                    if (renderer.forceRenderingOff || EchoCulling.IsDark(renderer)) continue;
                    if ((camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                        !GeometryUtility.TestPlanesAABB(frustum, renderer.bounds)) continue;
                    if (AcousticSurface.Find(renderer) != surface) continue;
                    renderer.GetSharedMaterials(slots);
                    for (int submesh = 0; submesh < slots.Count; submesh++)
                        commands.DrawRenderer(renderer, material, submesh);
                }
            }
            // Abyss geometry remains opaque; extinction is applied after the surface echo calculation.
            commands.SetGlobalVector("_AcousticDrawResponse", new Vector4(0, 1, 0, 0));
            foreach (EchoVoidSurface abyss in EchoVoidSurface.Active)
            {
                if (abyss == null || !abyss.isActiveAndEnabled) continue;
                commands.SetGlobalVector("_EchoAbyssFade", new Vector4(abyss.RimHeight,
                    Mathf.Max(0, abyss.fadeStartDepth),
                    Mathf.Max(abyss.fadeStartDepth + 0.1f, abyss.fadeEndDepth), abyss.useDepthFade ? 1 : 0));
                foreach (Renderer renderer in abyss.Renderers)
                {
                    if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                    if (renderer.forceRenderingOff) continue;
                    if ((camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                        !GeometryUtility.TestPlanesAABB(frustum, renderer.bounds)) continue;
                    renderer.GetSharedMaterials(slots);
                    for (int submesh = 0; submesh < slots.Count; submesh++)
                        commands.DrawRenderer(renderer, material, submesh);
                }
            }
            commands.SetGlobalVector("_EchoAbyssFade", Vector4.zero);
            foreach (var member in EcholocationEffect.Crew)
            {
                var skin = member.Key;
                if (!skin || !skin.enabled || !skin.gameObject.activeInHierarchy ||
                    skin.shadowCastingMode == ShadowCastingMode.ShadowsOnly ||
                    (camera.cullingMask & (1 << skin.gameObject.layer)) == 0 ||
                    !GeometryUtility.TestPlanesAABB(frustum, skin.bounds)) continue;
                // -2 identifies a diver, w distinguishes their own view from a teammate's.
                commands.SetGlobalVector("_AcousticDrawResponse", new Vector4(1, 1, -2, member.Value == camera ? 1 : 0));
                commands.DrawRenderer(skin, material, 0);
            }
            if (heldItem && heldItem.enabled && heldItem.gameObject.activeInHierarchy &&
                heldItem.shadowCastingMode != ShadowCastingMode.ShadowsOnly &&
                (camera.cullingMask & (1 << heldItem.gameObject.layer)) != 0)
            {
                // -3 uses the same strict depth match as the gloves, so fingers still occlude the item.
                commands.SetGlobalVector("_AcousticDrawResponse", new Vector4(1, 1, -3, 0));
                commands.DrawRenderer(heldItem, material, 0);
            }
            commands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
        }

        public void Dispose()
        {
            if (commands != null)
            {
                if (camera != null) camera.RemoveCommandBuffer(CameraEvent.BeforeImageEffectsOpaque, commands);
                commands.Release();
            }
            if (texture != null) { texture.Release(); UnityEngine.Object.DestroyImmediate(texture); }
            if (material != null) UnityEngine.Object.DestroyImmediate(material);
        }
    }
}
