using UnityEngine;

namespace EchoSound.Testing
{
    // Only the observation deck uses this camera. The sonar renderer takes over on descent.
    [RequireComponent(typeof(Camera))]
    public sealed class DockLens : MonoBehaviour
    {
        private Camera eye, reflection;
        private Material lens;
        private RenderTexture surface;
        private float plane;
        private int floorMask;

        public void Setup(Shader shader, Transform floor)
        {
            eye = GetComponent<Camera>();
            plane = floor.position.y;
            floorMask = 1 << floor.gameObject.layer;
            lens = new Material(shader);
            reflection = new GameObject("Wet deck reflection", typeof(Camera)).GetComponent<Camera>();
            reflection.enabled = false;
        }

        private void OnPreCull()
        {
            if (!reflection || !eye || eye.pixelHeight == 0) return;
            int width = Mathf.Clamp(eye.pixelWidth / 2, 128, 800);
            int height = Mathf.Clamp(eye.pixelHeight / 2, 72, 600);
            if (!surface || surface.width != width || surface.height != height)
            {
                if (surface) Destroy(surface);
                surface = new RenderTexture(width, height, 24)
                {
                    name = "Observation deck",
                    useMipMap = true,
                    filterMode = FilterMode.Trilinear
                };
            }

            // The reflective floor has its own layer. Everything else is above the deck,
            // including the window masks that must also be drawn by the mirrored camera.
            reflection.CopyFrom(eye);
            reflection.enabled = false;
            reflection.allowMSAA = false;
            reflection.allowHDR = false;
            reflection.useOcclusionCulling = false;
            reflection.depthTextureMode = DepthTextureMode.None;
            reflection.cullingMask &= ~floorMask;
            reflection.clearFlags = CameraClearFlags.SolidColor;
            reflection.backgroundColor = Color.black;
            reflection.targetTexture = surface;
            var flip = Matrix4x4.TRS(Vector3.up * (plane * 2), Quaternion.identity, new Vector3(1,-1,1));
            reflection.transform.position = flip.MultiplyPoint(eye.transform.position);
            reflection.worldToCameraMatrix = eye.worldToCameraMatrix * flip;
            reflection.projectionMatrix = eye.projectionMatrix;
            bool previous = GL.invertCulling;
            try
            {
                GL.invertCulling = !previous;
                reflection.Render();
            }
            finally
            {
                GL.invertCulling = previous;
            }
            Shader.SetGlobalTexture("_DockReflection", surface);
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (!lens)
            {
                Graphics.Blit(source, destination);
                return;
            }
            int width = Mathf.Max(1, source.width / 4);
            int height = Mathf.Max(1, source.height / 4);
            var a = RenderTexture.GetTemporary(width, height);
            var b = RenderTexture.GetTemporary(width, height);
            try
            {
                a.filterMode = b.filterMode = FilterMode.Bilinear;
                lens.SetFloat("_Spread", 1f);
                Graphics.Blit(source, a, lens, 0);
                for (int i = 0; i < 4; i++)
                {
                    lens.SetFloat("_Spread", .65f + i);
                    Graphics.Blit(a, b, lens, 1);
                    (a, b) = (b, a);
                }
                lens.SetTexture("_Halo", a);
                Graphics.Blit(source, destination, lens, 2);
            }
            finally
            {
                RenderTexture.ReleaseTemporary(a);
                RenderTexture.ReleaseTemporary(b);
            }
        }

        private void OnDisable()
        {
            Shader.SetGlobalTexture("_DockReflection", null);
            if (reflection) Destroy(reflection.gameObject);
            if (surface) Destroy(surface);
            if (lens) Destroy(lens);
        }
    }
}
