using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Renders the hovered enemy into a one-channel mask, expands that mask in
/// screen space, and composites a constant-width red silhouette outline.
/// </summary>
public sealed class EnemyHoverOutlineRendererFeature
    : ScriptableRendererFeature
{
    const string MaskShaderResourcePath =
        "VFX/EnemyTargeting/EnemyHoverOutlineMask";
    const string CompositeShaderResourcePath =
        "VFX/EnemyTargeting/EnemyHoverOutlineComposite";
    const string MaskShaderName =
        "NAN2026/VFX/Enemy Hover Outline Mask";
    const string CompositeShaderName =
        "NAN2026/VFX/Enemy Hover Outline Composite";

    [SerializeField, ColorUsage(false, true)] Color outlineColor =
        new(1.35f, 0.015f, 0.005f, 0.92f);
    [SerializeField, Range(1f, 6f)] float outlineWidth = 2.5f;

    Material maskMaterial;
    Material compositeMaterial;
    OutlinePass pass;

    public override void Create()
    {
        DisposeResources();

        Shader maskShader =
            Resources.Load<Shader>(MaskShaderResourcePath);
        if (maskShader == null)
            maskShader = Shader.Find(MaskShaderName);

        Shader compositeShader =
            Resources.Load<Shader>(CompositeShaderResourcePath);
        if (compositeShader == null)
            compositeShader = Shader.Find(CompositeShaderName);

        if (maskShader == null || compositeShader == null)
            return;

        maskMaterial = CoreUtils.CreateEngineMaterial(maskShader);
        compositeMaterial =
            CoreUtils.CreateEngineMaterial(compositeShader);
        pass = new OutlinePass(maskMaterial, compositeMaterial)
        {
            renderPassEvent =
                RenderPassEvent.AfterRenderingTransparents
        };
    }

#pragma warning disable CS0618
    public override void AddRenderPasses(
        ScriptableRenderer renderer,
        ref RenderingData renderingData)
    {
        CameraData cameraData = renderingData.cameraData;
        if (pass == null ||
            maskMaterial == null ||
            compositeMaterial == null ||
            cameraData.camera == null ||
            cameraData.cameraType != CameraType.Game ||
            cameraData.renderType != CameraRenderType.Base ||
            !EnemyHoverTargetRuntime.TryGetRenderers(
                out Renderer[] renderers))
        {
            return;
        }

        pass.Setup(
            renderers,
            outlineColor,
            Mathf.Clamp(outlineWidth, 1f, 6f));
        renderer.EnqueuePass(pass);
    }
#pragma warning restore CS0618

    protected override void Dispose(bool disposing)
    {
        DisposeResources();
    }

    void DisposeResources()
    {
        pass?.Dispose();
        pass = null;
        CoreUtils.Destroy(maskMaterial);
        CoreUtils.Destroy(compositeMaterial);
        maskMaterial = null;
        compositeMaterial = null;
    }

    sealed class OutlinePass : ScriptableRenderPass
    {
        static readonly int OutlineMaskProperty =
            Shader.PropertyToID("_EnemyHoverOutlineMask");
        static readonly int OutlineColorProperty =
            Shader.PropertyToID("_EnemyHoverOutlineColor");
        static readonly int OutlineWidthProperty =
            Shader.PropertyToID("_EnemyHoverOutlineWidth");

        readonly ProfilingSampler outlineProfilingSampler =
            new("Enemy Hover Outline");
        readonly Material maskMaterial;
        readonly Material compositeMaterial;

        Renderer[] renderers;
        RTHandle source;
        RTHandle depth;
        RTHandle mask;
        RTHandle temporaryColor;

        sealed class MaskPassData
        {
            public Renderer[] Renderers;
            public Material Material;
        }

        sealed class CompositePassData
        {
            public TextureHandle Source;
            public TextureHandle Mask;
            public Material Material;
        }

        public OutlinePass(
            Material maskMaterial,
            Material compositeMaterial)
        {
            this.maskMaterial = maskMaterial;
            this.compositeMaterial = compositeMaterial;
            requiresIntermediateTexture = true;
        }

        public void Setup(
            Renderer[] targetRenderers,
            Color color,
            float width)
        {
            renderers = targetRenderers;
            compositeMaterial.SetColor(
                OutlineColorProperty,
                color);
            compositeMaterial.SetFloat(
                OutlineWidthProperty,
                width);
        }

#pragma warning disable CS0618, CS0672
        public override void OnCameraSetup(
            CommandBuffer commandBuffer,
            ref RenderingData renderingData)
        {
            ScriptableRenderer renderer =
                renderingData.cameraData.renderer;
            source = renderer.cameraColorTargetHandle;
            depth = renderer.cameraDepthTargetHandle;

            RenderTextureDescriptor colorDescriptor =
                renderingData.cameraData.cameraTargetDescriptor;
            colorDescriptor.depthBufferBits = 0;
            colorDescriptor.msaaSamples = 1;
            RenderingUtils.ReAllocateHandleIfNeeded(
                ref temporaryColor,
                colorDescriptor,
                FilterMode.Bilinear,
                TextureWrapMode.Clamp,
                name: "_EnemyHoverOutlineSource");

            RenderTextureDescriptor maskDescriptor =
                colorDescriptor;
            maskDescriptor.graphicsFormat = GraphicsFormat.R8_UNorm;
            maskDescriptor.sRGB = false;
            RenderingUtils.ReAllocateHandleIfNeeded(
                ref mask,
                maskDescriptor,
                FilterMode.Point,
                TextureWrapMode.Clamp,
                name: "_EnemyHoverOutlineMask");
            ConfigureTarget(source);
        }

        public override void Execute(
            ScriptableRenderContext context,
            ref RenderingData renderingData)
        {
            if (source == null ||
                depth == null ||
                mask == null ||
                temporaryColor == null ||
                !HasDrawableRenderer(renderers))
            {
                return;
            }

            CommandBuffer commandBuffer =
                CommandBufferPool.Get();
            using (new ProfilingScope(
                       commandBuffer,
                       outlineProfilingSampler))
            {
                CoreUtils.SetRenderTarget(
                    commandBuffer,
                    mask,
                    depth,
                    ClearFlag.Color,
                    Color.black);
                DrawTargetRenderers(
                    commandBuffer,
                    renderers,
                    maskMaterial);

                Blitter.BlitCameraTexture(
                    commandBuffer,
                    source,
                    temporaryColor);
                commandBuffer.SetGlobalTexture(
                    OutlineMaskProperty,
                    mask.nameID);
                Blitter.BlitCameraTexture(
                    commandBuffer,
                    temporaryColor,
                    source,
                    compositeMaterial,
                    0);
            }

            context.ExecuteCommandBuffer(commandBuffer);
            commandBuffer.Clear();
            CommandBufferPool.Release(commandBuffer);
        }
#pragma warning restore CS0618, CS0672

        public override void RecordRenderGraph(
            RenderGraph renderGraph,
            ContextContainer frameData)
        {
            if (!HasDrawableRenderer(renderers))
                return;

            UniversalResourceData resourceData =
                frameData.Get<UniversalResourceData>();
            TextureHandle sourceTexture =
                resourceData.activeColorTexture;
            TextureHandle depthTexture =
                resourceData.activeDepthTexture;
            if (resourceData.isActiveTargetBackBuffer ||
                !sourceTexture.IsValid())
            {
                return;
            }

            TextureDesc maskDescription =
                renderGraph.GetTextureDesc(sourceTexture);
            maskDescription.name = "EnemyHoverOutlineMask";
            maskDescription.colorFormat = GraphicsFormat.R8_UNorm;
            maskDescription.depthBufferBits = DepthBits.None;
            maskDescription.msaaSamples = MSAASamples.None;
            maskDescription.bindTextureMS = false;
            maskDescription.filterMode = FilterMode.Point;
            maskDescription.wrapMode = TextureWrapMode.Clamp;
            maskDescription.clearBuffer = true;
            maskDescription.clearColor = Color.black;
            TextureHandle maskTexture =
                renderGraph.CreateTexture(maskDescription);

            using (IRasterRenderGraphBuilder builder =
                   renderGraph.AddRasterRenderPass<MaskPassData>(
                       "Enemy Hover Outline Mask",
                       out MaskPassData passData,
                       outlineProfilingSampler))
            {
                passData.Renderers = renderers;
                passData.Material = maskMaterial;
                builder.SetRenderAttachment(
                    maskTexture,
                    0,
                    AccessFlags.Write);
                if (depthTexture.IsValid())
                {
                    builder.SetRenderAttachmentDepth(
                        depthTexture,
                        AccessFlags.Read);
                }
                builder.SetRenderFunc(
                    static (
                        MaskPassData data,
                        RasterGraphContext context) =>
                    {
                        DrawTargetRenderers(
                            context.cmd,
                            data.Renderers,
                            data.Material);
                    });
            }

            TextureDesc destinationDescription =
                renderGraph.GetTextureDesc(sourceTexture);
            destinationDescription.name =
                "EnemyHoverOutlineColor";
            destinationDescription.clearBuffer = false;
            TextureHandle destinationTexture =
                renderGraph.CreateTexture(
                    destinationDescription);

            using (IRasterRenderGraphBuilder builder =
                   renderGraph.AddRasterRenderPass<CompositePassData>(
                       "Enemy Hover Outline Composite",
                       out CompositePassData passData,
                       outlineProfilingSampler))
            {
                passData.Source = sourceTexture;
                passData.Mask = maskTexture;
                passData.Material = compositeMaterial;
                builder.UseTexture(
                    sourceTexture,
                    AccessFlags.Read);
                builder.UseTexture(
                    maskTexture,
                    AccessFlags.Read);
                builder.SetRenderAttachment(
                    destinationTexture,
                    0,
                    AccessFlags.Write);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(
                    static (
                        CompositePassData data,
                        RasterGraphContext context) =>
                    {
                        context.cmd.SetGlobalTexture(
                            OutlineMaskProperty,
                            data.Mask);
                        Blitter.BlitTexture(
                            context.cmd,
                            data.Source,
                            Vector2.one,
                            data.Material,
                            0);
                    });
            }

            resourceData.cameraColor = destinationTexture;
        }

        public void Dispose()
        {
            mask?.Release();
            temporaryColor?.Release();
            mask = null;
            temporaryColor = null;
            source = null;
            depth = null;
            renderers = null;
        }

        static bool HasDrawableRenderer(Renderer[] candidates)
        {
            if (candidates == null)
                return false;

            for (int index = 0; index < candidates.Length; index++)
            {
                if (IsDrawable(candidates[index]))
                    return true;
            }
            return false;
        }

        static bool IsDrawable(Renderer renderer)
        {
            return
                renderer != null &&
                renderer.enabled &&
                !renderer.forceRenderingOff &&
                renderer.gameObject.activeInHierarchy &&
                GetSubMeshCount(renderer) > 0;
        }

        static int GetSubMeshCount(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinnedRenderer)
            {
                return skinnedRenderer.sharedMesh != null
                    ? skinnedRenderer.sharedMesh.subMeshCount
                    : 0;
            }

            if (renderer is MeshRenderer meshRenderer &&
                meshRenderer.TryGetComponent(
                    out MeshFilter meshFilter) &&
                meshFilter.sharedMesh != null)
            {
                return meshFilter.sharedMesh.subMeshCount;
            }

            return 0;
        }

        static void DrawTargetRenderers(
            CommandBuffer commandBuffer,
            Renderer[] candidates,
            Material material)
        {
            if (material == null || candidates == null)
                return;

            for (int rendererIndex = 0;
                 rendererIndex < candidates.Length;
                 rendererIndex++)
            {
                Renderer renderer = candidates[rendererIndex];
                if (!IsDrawable(renderer))
                    continue;

                int subMeshCount = GetSubMeshCount(renderer);
                for (int subMeshIndex = 0;
                     subMeshIndex < subMeshCount;
                     subMeshIndex++)
                {
                    commandBuffer.DrawRenderer(
                        renderer,
                        material,
                        subMeshIndex,
                        0);
                }
            }
        }

        static void DrawTargetRenderers(
            RasterCommandBuffer commandBuffer,
            Renderer[] candidates,
            Material material)
        {
            if (material == null || candidates == null)
                return;

            for (int rendererIndex = 0;
                 rendererIndex < candidates.Length;
                 rendererIndex++)
            {
                Renderer renderer = candidates[rendererIndex];
                if (!IsDrawable(renderer))
                    continue;

                int subMeshCount = GetSubMeshCount(renderer);
                for (int subMeshIndex = 0;
                     subMeshIndex < subMeshCount;
                     subMeshIndex++)
                {
                    commandBuffer.DrawRenderer(
                        renderer,
                        material,
                        subMeshIndex,
                        0);
                }
            }
        }
    }
}
