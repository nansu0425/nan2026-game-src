using UnityEngine;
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
    public Vector2 GroundAxisRight;
    public Vector2 GroundAxisForward;
    public bool UseGroundProjection;
    public float Progress;
    public float Opacity;
    public float MaximumRadius;
    public float RingWidth;
    public float Strength;
    public Color RefractionHighlightColor;
    public float RefractionHighlightStrength;
    public bool RenderBeforeTransparents;
    public bool HeatHazeEnabled;
    public float HeatHazeOpacity;
    public float HeatHazeRadius;
    public float HeatHazeStrength;
    public bool LinearEnabled;
    public Vector2 LinearDirection;
    public float LinearProgress;
    public float LinearOpacity;
    public float LinearLengthRatio;
    public float LinearPulseSpacingRatio;
    public float LinearSpreadRatio;
    public float LinearPulseHalfLengthRatio;
    public float LinearShellWidthRatio;
    public float LinearPulseDurationRatio;
    public float LinearStrength;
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
    static Camera warmupCamera;
    static bool warmupRequested;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetRuntimeState()
    {
        current = default;
        hasCurrent = false;
        renderedFrameCount = 0;
        lastRenderedCenter = new Vector2(0.5f, 0.5f);
        lastRenderedProgress = 0f;
        warmupCamera = null;
        warmupRequested = false;
    }

    public static bool HasActivePulse => hasCurrent;
    public static int RenderedFrameCount => renderedFrameCount;
    public static Vector2 LastRenderedCenter => lastRenderedCenter;
    public static float LastRenderedProgress => lastRenderedProgress;

    public static void RequestWarmup(Camera camera)
    {
        if (camera == null)
            return;

        warmupCamera = camera;
        warmupRequested = true;
    }

    public static void Set(in DarkKnightImpactDistortionData data)
    {
        current = data;
        hasCurrent =
            data.Owner != null &&
            data.Camera != null &&
            ((data.Opacity > 0.0001f &&
             data.Progress >= 0f &&
              data.Progress < 1f) ||
             (data.HeatHazeEnabled &&
              data.HeatHazeOpacity > 0.0001f) ||
             (data.LinearEnabled &&
              data.LinearOpacity > 0.0001f));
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

    internal static bool TryConsumeWarmup(Camera camera)
    {
        if (!warmupRequested ||
            camera == null ||
            warmupCamera != camera)
        {
            return false;
        }

        warmupRequested = false;
        warmupCamera = null;
        return true;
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

public sealed class DarkKnightImpactDistortionRendererFeature
    : ScriptableRendererFeature
{
    const string ShaderResourcePath =
        "VFX/GroundImpact/Dark/DarkImpactShockwaveDistortion";
    const string ShaderName =
        "NAN2026/VFX/Dark Impact Shockwave Distortion";

    static int availableFeatureCount;

    Material material;
    DistortionPass pass;
    bool registered;

    public static bool IsAvailable => availableFeatureCount > 0;

    public override void Create()
    {
        DisposeResources();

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
        if (material == null ||
            pass == null ||
            camera == null ||
            renderingData.cameraData.cameraType != CameraType.Game ||
            renderingData.cameraData.renderType != CameraRenderType.Base)
        {
            return;
        }

        bool hasActiveEffect =
            DarkKnightImpactDistortionRuntime.TryGet(
                camera,
                out DarkKnightImpactDistortionData data);
        bool isWarmup =
            !hasActiveEffect &&
            DarkKnightImpactDistortionRuntime.TryConsumeWarmup(camera);
        if (!hasActiveEffect && !isWarmup)
            return;

        if (isWarmup)
        {
            data = new DarkKnightImpactDistortionData
            {
                Camera = camera,
                Center = new Vector2(0.5f, 0.5f),
                Aspect = Mathf.Max(camera.aspect, 0.0001f),
                Progress = 1f,
                Opacity = 0f,
                MaximumRadius = 0.001f,
                RingWidth = 0.1f,
                RefractionHighlightColor = Color.clear,
                RenderBeforeTransparents = false
            };
        }

        pass.renderPassEvent = data.RenderBeforeTransparents
            ? RenderPassEvent.BeforeRenderingTransparents
            : RenderPassEvent.AfterRenderingTransparents;
        pass.Setup(data, hasActiveEffect);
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
        CoreUtils.Destroy(material);
        material = null;
        pass = null;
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
        static readonly int GroundAxisRightProperty =
            Shader.PropertyToID("_GroundAxisRight");
        static readonly int GroundAxisForwardProperty =
            Shader.PropertyToID("_GroundAxisForward");
        static readonly int UseGroundProjectionProperty =
            Shader.PropertyToID("_UseGroundProjection");
        static readonly int MaximumRadiusProperty =
            Shader.PropertyToID("_MaximumRadius");
        static readonly int RingWidthProperty =
            Shader.PropertyToID("_RingWidth");
        static readonly int StrengthProperty =
            Shader.PropertyToID("_DistortionStrength");
        static readonly int RefractionHighlightColorProperty =
            Shader.PropertyToID("_RefractionHighlightColor");
        static readonly int RefractionHighlightStrengthProperty =
            Shader.PropertyToID("_RefractionHighlightStrength");
        static readonly int HeatHazeEnabledProperty =
            Shader.PropertyToID("_HeatHazeEnabled");
        static readonly int HeatHazeOpacityProperty =
            Shader.PropertyToID("_HeatHazeOpacity");
        static readonly int HeatHazeRadiusProperty =
            Shader.PropertyToID("_HeatHazeRadius");
        static readonly int HeatHazeStrengthProperty =
            Shader.PropertyToID("_HeatHazeStrength");
        static readonly int LinearEnabledProperty =
            Shader.PropertyToID("_LinearEnabled");
        static readonly int LinearDirectionProperty =
            Shader.PropertyToID("_LinearDirection");
        static readonly int LinearProgressProperty =
            Shader.PropertyToID("_LinearProgress");
        static readonly int LinearOpacityProperty =
            Shader.PropertyToID("_LinearOpacity");
        static readonly int LinearLengthRatioProperty =
            Shader.PropertyToID("_LinearLengthRatio");
        static readonly int LinearPulseSpacingRatioProperty =
            Shader.PropertyToID("_LinearPulseSpacingRatio");
        static readonly int LinearSpreadRatioProperty =
            Shader.PropertyToID("_LinearSpreadRatio");
        static readonly int LinearPulseHalfLengthRatioProperty =
            Shader.PropertyToID("_LinearPulseHalfLengthRatio");
        static readonly int LinearShellWidthRatioProperty =
            Shader.PropertyToID("_LinearShellWidthRatio");
        static readonly int LinearPulseDurationRatioProperty =
            Shader.PropertyToID("_LinearPulseDurationRatio");
        static readonly int LinearStrengthProperty =
            Shader.PropertyToID("_LinearDistortionStrength");
        static readonly int SeedProperty =
            Shader.PropertyToID("_Seed");

        readonly ProfilingSampler distortionProfilingSampler =
            new("Dark Knight Impact Distortion");
        readonly Material material;
        RTHandle source;
        RTHandle temporary;
        DarkKnightImpactDistortionData data;
        bool recordRenderedFrame;

        public DistortionPass(Material material)
        {
            this.material = material;
            requiresIntermediateTexture = true;
        }

        public void Setup(
            in DarkKnightImpactDistortionData data,
            bool shouldRecordRenderedFrame = true)
        {
            this.data = data;
            recordRenderedFrame = shouldRecordRenderedFrame;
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

            if (recordRenderedFrame)
            {
                DarkKnightImpactDistortionRuntime.MarkRendered(
                    data.Center,
                    data.Progress);
            }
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
            if (recordRenderedFrame)
            {
                DarkKnightImpactDistortionRuntime.MarkRendered(
                    data.Center,
                    data.Progress);
            }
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
            material.SetVector(
                GroundAxisRightProperty,
                new Vector4(
                    data.GroundAxisRight.x,
                    data.GroundAxisRight.y,
                    0f,
                    0f));
            material.SetVector(
                GroundAxisForwardProperty,
                new Vector4(
                    data.GroundAxisForward.x,
                    data.GroundAxisForward.y,
                    0f,
                    0f));
            material.SetFloat(
                UseGroundProjectionProperty,
                data.UseGroundProjection ? 1f : 0f);
            material.SetFloat(
                MaximumRadiusProperty,
                data.MaximumRadius);
            material.SetFloat(
                RingWidthProperty,
                data.RingWidth);
            material.SetFloat(
                StrengthProperty,
                data.Strength);
            material.SetColor(
                RefractionHighlightColorProperty,
                data.RefractionHighlightColor);
            material.SetFloat(
                RefractionHighlightStrengthProperty,
                data.RefractionHighlightStrength);
            material.SetFloat(
                HeatHazeEnabledProperty,
                data.HeatHazeEnabled ? 1f : 0f);
            material.SetFloat(
                HeatHazeOpacityProperty,
                data.HeatHazeOpacity);
            material.SetFloat(
                HeatHazeRadiusProperty,
                data.HeatHazeRadius);
            material.SetFloat(
                HeatHazeStrengthProperty,
                data.HeatHazeStrength);
            material.SetFloat(
                LinearEnabledProperty,
                data.LinearEnabled ? 1f : 0f);
            material.SetVector(
                LinearDirectionProperty,
                new Vector4(
                    data.LinearDirection.x,
                    data.LinearDirection.y,
                    0f,
                    0f));
            material.SetFloat(
                LinearProgressProperty,
                data.LinearProgress);
            material.SetFloat(
                LinearOpacityProperty,
                data.LinearOpacity);
            material.SetFloat(
                LinearLengthRatioProperty,
                data.LinearLengthRatio);
            material.SetFloat(
                LinearPulseSpacingRatioProperty,
                data.LinearPulseSpacingRatio);
            material.SetFloat(
                LinearSpreadRatioProperty,
                data.LinearSpreadRatio);
            material.SetFloat(
                LinearPulseHalfLengthRatioProperty,
                data.LinearPulseHalfLengthRatio);
            material.SetFloat(
                LinearShellWidthRatioProperty,
                data.LinearShellWidthRatio);
            material.SetFloat(
                LinearPulseDurationRatioProperty,
                data.LinearPulseDurationRatio);
            material.SetFloat(
                LinearStrengthProperty,
                data.LinearStrength);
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
