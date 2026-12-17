using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace A3
{
    // Frosted glass for the HUD: after post-processing, the game camera's image is downsampled to a quarter and blurred
    // (3 Kawase passes) into a persistent texture, _A3UIBlur, which the A3/UIGlass panels sample behind themselves.
    // The pass is added from code (no renderer asset change) for the camera given in Track().
    public class A3GlassBlur : MonoBehaviour
    {
        public Camera targetCamera;
        static readonly int BlurId = Shader.PropertyToID("_A3UIBlur"), OnId = Shader.PropertyToID("_A3UIBlurOn"), FlipId = Shader.PropertyToID("_A3UIBlurFlip");
        BlurPass pass;
        RTHandle rt;
        Material mat;

        void OnEnable()
        {
            var sh = Shader.Find("Hidden/A3/GlassBlur");
            if (!sh) { Shader.SetGlobalFloat(OnId, 0f); enabled = false; return; }
            mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            pass = new BlurPass { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing, mat = mat };
            RenderPipelineManager.beginCameraRendering += OnBegin;
            Shader.SetGlobalFloat(FlipId, SystemInfo.graphicsUVStartsAtTop ? 0f : 0f);
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBegin;
            Shader.SetGlobalFloat(OnId, 0f);
            rt?.Release(); rt = null;
            if (mat) Destroy(mat);
        }

        void OnBegin(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam.cameraType != CameraType.Game || cam.targetTexture != null || (targetCamera && cam != targetCamera)) return;
            int w = Mathf.Max(8, cam.pixelWidth / 4), h = Mathf.Max(8, cam.pixelHeight / 4);
            if (rt == null || rt.rt == null || rt.rt.width != w || rt.rt.height != h)
            {
                rt?.Release();
                rt = RTHandles.Alloc(w, h, colorFormat: GraphicsFormat.R16G16B16A16_SFloat, filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "A3 UI Blur");
                Shader.SetGlobalTexture(BlurId, rt.rt);
            }
            mat.SetVector("_A3Texel", new Vector4(1f / w, 1f / h, 0, 0));
            pass.target = rt;
            var data = cam.GetUniversalAdditionalCameraData();
            if (data && data.scriptableRenderer != null) { data.scriptableRenderer.EnqueuePass(pass); Shader.SetGlobalFloat(OnId, 1f); }
        }

        class BlurPass : ScriptableRenderPass
        {
            public Material mat; public RTHandle target;
            public override void RecordRenderGraph(RenderGraph rg, ContextContainer frameData)
            {
                var res = frameData.Get<UniversalResourceData>();
                if (res.isActiveTargetBackBuffer || target == null) return;
                var src = res.activeColorTexture;
                var dst = rg.ImportTexture(target);
                var desc = rg.GetTextureDesc(dst);
                desc.name = "A3 blur A"; desc.clearBuffer = false;
                var a = rg.CreateTexture(desc); desc.name = "A3 blur B"; var b = rg.CreateTexture(desc);
                rg.AddBlitPass(src, a, Vector2.one, Vector2.zero, passName: "A3 glass downsample");
                rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(a, b, mat, 0), "A3 glass blur 1");
                rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(b, a, mat, 1), "A3 glass blur 2");
                rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(a, dst, mat, 2), "A3 glass blur 3");
            }
        }
    }
}
