using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

public struct DarkKnightImpactDistortionData
{
    public Object Owner;
    public Camera Camera;
    public Vector2 Center;
    public float Aspect;
    public float Progress;
    public float Opacity;
    public float MaximumRadius;
    public float RingWidth;
    public float Strength;
    public float Seed;
    public Texture BaseTexture;
    public Texture IntensityMask;
    public Texture NormalTexture;
    public Texture NoiseTexture;
    public Texture OpacityMask;
}

public static class DarkKnightImpactDistortionRuntime
{
    static DarkKnightImpactDistortionData current;
    static bool hasCurrent;
    static int renderedFrameCount;
    static Vector2 lastRenderedCenter = new(0.5f, 0.5f);
    static float lastRenderedProgress;

    public static bool HasActivePulse => hasCurrent;
    public static int RenderedFrameCount => renderedFrameCount;
    public static Vector2 LastRenderedCenter => lastRenderedCenter;
    public static float LastRenderedProgress => lastRenderedProgress;

    public static void Set(in DarkKnightImpactDistortionData data)
    {
        current = data;
        hasCurrent =
            data.Owner != null &&
            data.Camera != null &&
            data.Opacity > 0.0001f &&
            data.Progress >= 0f &&
            data.Progress < 1f;
    }

    public static bool TryGet(
        Camera camera,
        out DarkKnightImpactDistortionData data)
    {
        data = current;
        return hasCurrent &&
               camera != null &&
               current.Camera == camera;
    }

    public static void Clear(Object owner)
    {
        if (!hasCurrent || current.Owner != owner)
            return;

        current = default;
        hasCurrent = false;
    }

    internal static void MarkRendered(
        Vector2 center,
        float progress)
    {
        renderedFrameCount++;
        lastRenderedCenter = center;
        lastRenderedProgress = progress;
    }
}

public static class DarkKnightCrevasseStencilRuntime
{
    static readonly HashSet<Object> ActiveMasks = new();
    static int renderedFrameCount;

    public static bool HasActiveMasks => ActiveMasks.Count > 0;
    public static int ActiveMaskCount => ActiveMasks.Count;
    public static int RenderedFrameCount => renderedFrameCount;

    public static void SetActive(Object owner, bool active)
    {
        if (owner == null)
            return;

        if (active)
            ActiveMasks.Add(owner);
        else
            ActiveMasks.Remove(owner);
    }

    [RuntimeInitializeOnLoadMethod(
        RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset()
    {
        ActiveMasks.Clear();
        renderedFrameCount = 0;
    }

    internal static void MarkRendered()
    {
        renderedFrameCount++;
    }
}

public sealed class DarkKnightImpactDistortionRendererFeature
    : ScriptableRendererFeature
{
    const string ShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkImpactShockwaveDistortion";
    const string ShaderName =
        "NAN2026/VFX/Dark Impact Shockwave Distortion";

    static int availableFeatureCount;

    Material material;
    CrevasseStencilPass crevasseStencilPass;
    DistortionPass pass;
    bool registered;

    public static bool IsAvailable => availableFeatureCount > 0;

    public override void Create()
    {
        DisposeResources();

        crevasseStencilPass = new CrevasseStencilPass
        {
            renderPassEvent =
                RenderPassEvent.BeforeRenderingPrePasses
        };

        Shader shader = Resources.Load<Shader>(ShaderResourcePath);
        if (shader == null)
            shader = Shader.Find(ShaderName);
        if (shader == null)
            return;

        material = CoreUtils.CreateEngineMaterial(shader);
        pass = new DistortionPass(material)
        {
            renderPassEvent =
                RenderPassEvent.AfterRenderingTransparents
        };
        registered = true;
        availableFeatureCount++;
    }

#pragma warning disable CS0618
    public override void AddRenderPasses(
        ScriptableRenderer renderer,
        ref RenderingData renderingData)
    {
        Camera camera = renderingData.cameraData.camera;
        bool supportedCamera =
            camera != null &&
            renderingData.cameraData.cameraType == CameraType.Game &&
            renderingData.cameraData.renderType == CameraRenderType.Base;
        if (supportedCamera &&
            crevasseStencilPass != null &&
            DarkKnightCrevasseStencilRuntime.HasActiveMasks)
        {
            renderer.EnqueuePass(crevasseStencilPass);
        }

        if (!supportedCamera ||
            material == null ||
            pass == null ||
            !DarkKnightImpactDistortionRuntime.TryGet(
                camera,
                out DarkKnightImpactDistortionData data))
        {
            return;
        }

        pass.Setup(data);
        renderer.EnqueuePass(pass);
    }
#pragma warning restore CS0618

    protected override void Dispose(bool disposing)
    {
        DisposeResources();
    }

    void DisposeResources()
    {
        if (registered)
        {
            availableFeatureCount =
                Mathf.Max(0, availableFeatureCount - 1);
            registered = false;
        }

        pass?.Dispose();
        crevasseStencilPass?.Dispose();
        crevasseStencilPass = null;
        CoreUtils.Destroy(material);
        material = null;
        pass = null;
    }

    sealed class CrevasseStencilPass : ScriptableRenderPass
    {
        const int GroundLayerMask = 1 << 6;

        static readonly int GroundVisibilityTextureProperty =
            Shader.PropertyToID(
                "_DarkKnightCrevasseGroundVisibilityTexture");
        static readonly ShaderTagId DepthOnlyTag =
            new("DepthOnly");
        static readonly ShaderTagId GroundVisibilityTag =
            new("DarkKnightCrevasseGroundVisibility");
        static readonly ShaderTagId CrevasseStencilTag =
            new("DarkKnightCrevasseStencil");
        readonly List<ShaderTagId> stencilShaderTags =
            new() { CrevasseStencilTag };
        readonly List<ShaderTagId> depthShaderTags =
            new() { DepthOnlyTag };
        readonly List<ShaderTagId> groundVisibilityShaderTags =
            new() { GroundVisibilityTag };
        readonly ProfilingSampler visibilityDepthProfilingSampler =
            new("Dark Knight Crevasse Visibility Depth");
        readonly ProfilingSampler groundVisibilityProfilingSampler =
            new("Dark Knight Crevasse Ground Visibility");
        readonly ProfilingSampler stencilProfilingSampler =
            new("Dark Knight Crevasse Stencil");

        RTHandle visibilityDepth;
        RTHandle groundVisibilityTexture;

        sealed class VisibilityDepthPassData
        {
            public RendererListHandle RendererList;
        }

        sealed class GroundVisibilityPassData
        {
            public RendererListHandle RendererList;
        }

        sealed class StencilPassData
        {
            public RendererListHandle RendererList;
            public TextureHandle GroundVisibilityTexture;
        }

#pragma warning disable CS0618, CS0672
        public override void OnCameraSetup(
            CommandBuffer commandBuffer,
            ref RenderingData renderingData)
        {
            RenderTextureDescriptor depthDescriptor =
                renderingData.cameraData.cameraTargetDescriptor;
            depthDescriptor.graphicsFormat = GraphicsFormat.None;
            if (depthDescriptor.depthStencilFormat ==
                GraphicsFormat.None)
            {
                depthDescriptor.depthStencilFormat =
                    CoreUtils.GetDefaultDepthStencilFormat();
            }
            depthDescriptor.msaaSamples = 1;
            depthDescriptor.bindMS = false;
            depthDescriptor.useMipMap = false;
            depthDescriptor.autoGenerateMips = false;
            RenderingUtils.ReAllocateHandleIfNeeded(
                ref visibilityDepth,
                depthDescriptor,
                FilterMode.Point,
                TextureWrapMode.Clamp,
                name:
                    "_DarkKnightCrevasseVisibilityDepth");

            RenderTextureDescriptor visibilityDescriptor =
                renderingData.cameraData.cameraTargetDescriptor;
            visibilityDescriptor.graphicsFormat =
                GraphicsFormat.R8_UNorm;
            visibilityDescriptor.depthStencilFormat =
                GraphicsFormat.None;
            visibilityDescriptor.depthBufferBits = 0;
            visibilityDescriptor.msaaSamples = 1;
            visibilityDescriptor.bindMS = false;
            visibilityDescriptor.sRGB = false;
            visibilityDescriptor.useMipMap = false;
            visibilityDescriptor.autoGenerateMips = false;
            RenderingUtils.ReAllocateHandleIfNeeded(
                ref groundVisibilityTexture,
                visibilityDescriptor,
                FilterMode.Point,
                TextureWrapMode.Clamp,
                name:
                    "_DarkKnightCrevasseGroundVisibilityTexture");

            ConfigureTarget(
                renderingData.cameraData.renderer
                    .cameraDepthTargetHandle);
            ConfigureClear(ClearFlag.None, Color.black);
        }

        public override void Execute(
            ScriptableRenderContext context,
            ref RenderingData renderingData)
        {
            SortingCriteria sortingCriteria =
                renderingData.cameraData.defaultOpaqueSortFlags;
            DrawingSettings depthDrawingSettings =
                CreateDrawingSettings(
                    DepthOnlyTag,
                    ref renderingData,
                    sortingCriteria);
            FilteringSettings depthFilteringSettings =
                new(RenderQueueRange.opaque);
            DrawingSettings groundVisibilityDrawingSettings =
                CreateDrawingSettings(
                    GroundVisibilityTag,
                    ref renderingData,
                    sortingCriteria);
            FilteringSettings groundVisibilityFilteringSettings =
                new(
                    RenderQueueRange.opaque,
                    GroundLayerMask);
            DrawingSettings stencilDrawingSettings =
                CreateDrawingSettings(
                    CrevasseStencilTag,
                    ref renderingData,
                    sortingCriteria);
            FilteringSettings stencilFilteringSettings =
                new(RenderQueueRange.opaque);

            CommandBuffer commandBuffer =
                CommandBufferPool.Get();
            using (new ProfilingScope(
                       commandBuffer,
                       stencilProfilingSampler))
            {
                CoreUtils.SetRenderTarget(
                    commandBuffer,
                    visibilityDepth,
                    ClearFlag.DepthStencil,
                    Color.black);
                context.ExecuteCommandBuffer(commandBuffer);
                commandBuffer.Clear();
                context.DrawRenderers(
                    renderingData.cullResults,
                    ref depthDrawingSettings,
                    ref depthFilteringSettings);

                CoreUtils.SetRenderTarget(
                    commandBuffer,
                    groundVisibilityTexture,
                    visibilityDepth,
                    ClearFlag.Color,
                    Color.black);
                context.ExecuteCommandBuffer(commandBuffer);
                commandBuffer.Clear();
                context.DrawRenderers(
                    renderingData.cullResults,
                    ref groundVisibilityDrawingSettings,
                    ref groundVisibilityFilteringSettings);

                commandBuffer.SetGlobalTexture(
                    GroundVisibilityTextureProperty,
                    groundVisibilityTexture.nameID);
                CoreUtils.SetRenderTarget(
                    commandBuffer,
                    renderingData.cameraData.renderer
                        .cameraDepthTargetHandle);
                context.ExecuteCommandBuffer(commandBuffer);
                commandBuffer.Clear();
                context.DrawRenderers(
                    renderingData.cullResults,
                    ref stencilDrawingSettings,
                    ref stencilFilteringSettings);
                DarkKnightCrevasseStencilRuntime.MarkRendered();
            }

            context.ExecuteCommandBuffer(commandBuffer);
            CommandBufferPool.Release(commandBuffer);
        }
#pragma warning restore CS0618, CS0672

        public override void RecordRenderGraph(
            RenderGraph renderGraph,
            ContextContainer frameData)
        {
            UniversalResourceData resourceData =
                frameData.Get<UniversalResourceData>();
            if (!resourceData.activeDepthTexture.IsValid())
                return;

            UniversalRenderingData renderingData =
                frameData.Get<UniversalRenderingData>();
            UniversalCameraData cameraData =
                frameData.Get<UniversalCameraData>();
            UniversalLightData lightData =
                frameData.Get<UniversalLightData>();

            RenderTextureDescriptor depthDescriptor =
                cameraData.cameraTargetDescriptor;
            depthDescriptor.graphicsFormat = GraphicsFormat.None;
            if (depthDescriptor.depthStencilFormat ==
                GraphicsFormat.None)
            {
                depthDescriptor.depthStencilFormat =
                    CoreUtils.GetDefaultDepthStencilFormat();
            }
            depthDescriptor.msaaSamples = 1;
            depthDescriptor.bindMS = false;
            depthDescriptor.useMipMap = false;
            depthDescriptor.autoGenerateMips = false;
            TextureHandle visibilityDepthTexture =
                UniversalRenderer.CreateRenderGraphTexture(
                    renderGraph,
                    depthDescriptor,
                    "_DarkKnightCrevasseVisibilityDepth",
                    true,
                    FilterMode.Point);

            RenderTextureDescriptor visibilityDescriptor =
                cameraData.cameraTargetDescriptor;
            visibilityDescriptor.graphicsFormat =
                GraphicsFormat.R8_UNorm;
            visibilityDescriptor.depthStencilFormat =
                GraphicsFormat.None;
            visibilityDescriptor.depthBufferBits = 0;
            visibilityDescriptor.msaaSamples = 1;
            visibilityDescriptor.bindMS = false;
            visibilityDescriptor.sRGB = false;
            visibilityDescriptor.useMipMap = false;
            visibilityDescriptor.autoGenerateMips = false;
            TextureHandle groundVisibility =
                UniversalRenderer.CreateRenderGraphTexture(
                    renderGraph,
                    visibilityDescriptor,
                    "_DarkKnightCrevasseGroundVisibilityTexture",
                    true,
                    FilterMode.Point);

            DrawingSettings depthDrawingSettings =
                RenderingUtils.CreateDrawingSettings(
                    depthShaderTags,
                    renderingData,
                    cameraData,
                    lightData,
                    cameraData.defaultOpaqueSortFlags);
            FilteringSettings depthFilteringSettings =
                new(RenderQueueRange.opaque);
            RendererListParams depthRendererListParameters =
                new(
                    renderingData.cullResults,
                    depthDrawingSettings,
                    depthFilteringSettings);

            using (IRasterRenderGraphBuilder builder =
                   renderGraph.AddRasterRenderPass<
                       VisibilityDepthPassData>(
                       "Dark Knight Crevasse Visibility Depth",
                       out VisibilityDepthPassData passData,
                       visibilityDepthProfilingSampler))
            {
                passData.RendererList =
                    renderGraph.CreateRendererList(
                        depthRendererListParameters);
                if (!passData.RendererList.IsValid())
                    return;

                builder.UseRendererList(passData.RendererList);
                builder.SetRenderAttachmentDepth(
                    visibilityDepthTexture,
                    AccessFlags.WriteAll);
                builder.SetRenderFunc(
                    static (
                        VisibilityDepthPassData data,
                        RasterGraphContext context) =>
                    {
                        context.cmd.DrawRendererList(
                            data.RendererList);
                    });
            }

            DrawingSettings groundVisibilityDrawingSettings =
                RenderingUtils.CreateDrawingSettings(
                    groundVisibilityShaderTags,
                    renderingData,
                    cameraData,
                    lightData,
                    cameraData.defaultOpaqueSortFlags);
            FilteringSettings groundVisibilityFilteringSettings =
                new(
                    RenderQueueRange.opaque,
                    GroundLayerMask);
            RendererListParams
                groundVisibilityRendererListParameters =
                    new(
                        renderingData.cullResults,
                        groundVisibilityDrawingSettings,
                        groundVisibilityFilteringSettings);

            using (IRasterRenderGraphBuilder
                   groundVisibilityBuilder =
                   renderGraph.AddRasterRenderPass<
                       GroundVisibilityPassData>(
                       "Dark Knight Crevasse Ground Visibility",
                       out GroundVisibilityPassData
                           groundVisibilityPassData,
                       groundVisibilityProfilingSampler))
            {
                groundVisibilityPassData.RendererList =
                    renderGraph.CreateRendererList(
                        groundVisibilityRendererListParameters);
                if (!groundVisibilityPassData.RendererList.IsValid())
                    return;

                groundVisibilityBuilder.UseRendererList(
                    groundVisibilityPassData.RendererList);
                groundVisibilityBuilder.SetRenderAttachment(
                    groundVisibility,
                    0,
                    AccessFlags.WriteAll);
                groundVisibilityBuilder.SetRenderAttachmentDepth(
                    visibilityDepthTexture,
                    AccessFlags.Read);
                groundVisibilityBuilder.SetRenderFunc(
                    static (
                        GroundVisibilityPassData data,
                        RasterGraphContext context) =>
                    {
                        context.cmd.DrawRendererList(
                            data.RendererList);
                    });
            }

            DrawingSettings stencilDrawingSettings =
                RenderingUtils.CreateDrawingSettings(
                    stencilShaderTags,
                    renderingData,
                    cameraData,
                    lightData,
                    cameraData.defaultOpaqueSortFlags);
            FilteringSettings stencilFilteringSettings =
                new(RenderQueueRange.opaque);
            RendererListParams stencilRendererListParameters =
                new(
                    renderingData.cullResults,
                    stencilDrawingSettings,
                    stencilFilteringSettings);

            using (IRasterRenderGraphBuilder stencilBuilder =
                   renderGraph.AddRasterRenderPass<StencilPassData>(
                       "Dark Knight Crevasse Stencil",
                       out StencilPassData stencilPassData,
                       stencilProfilingSampler))
            {
                stencilPassData.RendererList =
                    renderGraph.CreateRendererList(
                        stencilRendererListParameters);
                stencilPassData.GroundVisibilityTexture =
                    groundVisibility;
                if (!stencilPassData.RendererList.IsValid())
                    return;

                stencilBuilder.UseRendererList(
                    stencilPassData.RendererList);
                stencilBuilder.UseTexture(
                    groundVisibility,
                    AccessFlags.Read);
                // On WebGL's native render-pass path, binding only the
                // camera depth target can leave the camera color target's
                // first-use clear until the following opaque pass. That
                // clear also wipes the stencil value written here. Bind the
                // color target now so the camera clear happens before the
                // stencil draw. The mask shader uses ColorMask 0, so this
                // pass does not alter the camera color.
                if (resourceData.activeColorTexture.IsValid())
                {
                    stencilBuilder.SetRenderAttachment(
                        resourceData.activeColorTexture,
                        0,
                        AccessFlags.ReadWrite);
                }
                stencilBuilder.SetRenderAttachmentDepth(
                    resourceData.activeDepthTexture,
                    AccessFlags.ReadWrite);
                stencilBuilder.AllowGlobalStateModification(true);
                stencilBuilder.SetRenderFunc(
                    static (
                        StencilPassData data,
                        RasterGraphContext context) =>
                    {
                        context.cmd.SetGlobalTexture(
                            GroundVisibilityTextureProperty,
                            data.GroundVisibilityTexture);
                        context.cmd.DrawRendererList(
                            data.RendererList);
                        DarkKnightCrevasseStencilRuntime.MarkRendered();
                    });
            }
        }

        public void Dispose()
        {
            visibilityDepth?.Release();
            visibilityDepth = null;
            groundVisibilityTexture?.Release();
            groundVisibilityTexture = null;
        }
    }

    sealed class DistortionPass : ScriptableRenderPass
    {
        static readonly int ProgressProperty =
            Shader.PropertyToID("_Progress");
        static readonly int OpacityProperty =
            Shader.PropertyToID("_Opacity");
        static readonly int ImpactCenterProperty =
            Shader.PropertyToID("_ImpactCenter");
        static readonly int ImpactAspectProperty =
            Shader.PropertyToID("_ImpactAspect");
        static readonly int MaximumRadiusProperty =
            Shader.PropertyToID("_MaximumRadius");
        static readonly int RingWidthProperty =
            Shader.PropertyToID("_RingWidth");
        static readonly int StrengthProperty =
            Shader.PropertyToID("_DistortionStrength");
        static readonly int SeedProperty =
            Shader.PropertyToID("_Seed");

        readonly ProfilingSampler distortionProfilingSampler =
            new("Dark Knight Impact Distortion");
        readonly Material material;
        RTHandle source;
        RTHandle temporary;
        DarkKnightImpactDistortionData data;

        public DistortionPass(Material material)
        {
            this.material = material;
            requiresIntermediateTexture = true;
        }

        public void Setup(
            in DarkKnightImpactDistortionData data)
        {
            this.data = data;
        }

#pragma warning disable CS0618, CS0672
        public override void OnCameraSetup(
            CommandBuffer commandBuffer,
            ref RenderingData renderingData)
        {
            source =
                renderingData.cameraData.renderer
                    .cameraColorTargetHandle;
            RenderTextureDescriptor descriptor =
                renderingData.cameraData.cameraTargetDescriptor;
            descriptor.depthBufferBits = 0;
            descriptor.msaaSamples = 1;
            RenderingUtils.ReAllocateHandleIfNeeded(
                ref temporary,
                descriptor,
                FilterMode.Bilinear,
                TextureWrapMode.Clamp,
                name: "_DarkKnightImpactDistortionSource");
            ConfigureTarget(source);
        }

        public override void Execute(
            ScriptableRenderContext context,
            ref RenderingData renderingData)
        {
            if (material == null ||
                source == null ||
                temporary == null)
            {
                return;
            }

            ApplyMaterialProperties();
            CommandBuffer commandBuffer =
                CommandBufferPool.Get();
            using (new ProfilingScope(
                       commandBuffer,
                       distortionProfilingSampler))
            {
                Blitter.BlitCameraTexture(
                    commandBuffer,
                    source,
                    temporary);
                Blitter.BlitCameraTexture(
                    commandBuffer,
                    temporary,
                    source,
                    material,
                    0);
            }
            context.ExecuteCommandBuffer(commandBuffer);
            commandBuffer.Clear();
            CommandBufferPool.Release(commandBuffer);

            DarkKnightImpactDistortionRuntime.MarkRendered(
                data.Center,
                data.Progress);
        }
#pragma warning restore CS0618, CS0672

        public override void RecordRenderGraph(
            RenderGraph renderGraph,
            ContextContainer frameData)
        {
            UniversalResourceData resourceData =
                frameData.Get<UniversalResourceData>();
            if (resourceData.isActiveTargetBackBuffer)
                return;

            TextureHandle sourceTexture =
                resourceData.activeColorTexture;
            if (!sourceTexture.IsValid() || material == null)
                return;

            ApplyMaterialProperties();
            TextureDesc destinationDescription =
                renderGraph.GetTextureDesc(sourceTexture);
            destinationDescription.name =
                "DarkKnightImpactDistortionColor";
            destinationDescription.clearBuffer = false;
            TextureHandle destinationTexture =
                renderGraph.CreateTexture(
                    destinationDescription);
            RenderGraphUtils.BlitMaterialParameters parameters =
                new(
                    sourceTexture,
                    destinationTexture,
                    material,
                    0);
            renderGraph.AddBlitPass(
                parameters,
                "Dark Knight Impact Distortion");
            resourceData.cameraColor = destinationTexture;
            DarkKnightImpactDistortionRuntime.MarkRendered(
                data.Center,
                data.Progress);
        }

        public void Dispose()
        {
            temporary?.Release();
            temporary = null;
            source = null;
        }

        void ApplyMaterialProperties()
        {
            material.SetFloat(ProgressProperty, data.Progress);
            material.SetFloat(OpacityProperty, data.Opacity);
            material.SetVector(
                ImpactCenterProperty,
                new Vector4(
                    data.Center.x,
                    data.Center.y,
                    0f,
                    0f));
            material.SetFloat(
                ImpactAspectProperty,
                data.Aspect);
            material.SetFloat(
                MaximumRadiusProperty,
                data.MaximumRadius);
            material.SetFloat(
                RingWidthProperty,
                data.RingWidth);
            material.SetFloat(
                StrengthProperty,
                data.Strength);
            material.SetFloat(SeedProperty, data.Seed);
            material.SetTexture(
                "_BaseTexture",
                data.BaseTexture);
            material.SetTexture(
                "_IntensityMask",
                data.IntensityMask);
            material.SetTexture(
                "_NoiseDistortionTexture",
                data.NormalTexture);
            material.SetTexture(
                "_NoiseTexture",
                data.NoiseTexture);
            material.SetTexture(
                "_OpacityMask",
                data.OpacityMask);
        }
    }
}
