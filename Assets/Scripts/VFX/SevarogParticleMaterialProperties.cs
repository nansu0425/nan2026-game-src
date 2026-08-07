using UnityEngine;

[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystemRenderer))]
public sealed class SevarogParticleMaterialProperties : MonoBehaviour
{
    static readonly int ParticleAlphaScaleId =
        Shader.PropertyToID("_ParticleAlphaScale");
    static readonly int ParticleColorScaleId =
        Shader.PropertyToID("_ParticleColorScale");

    [SerializeField, Min(0f)] float particleAlphaScale = 1f;
    [SerializeField] Vector3 particleColorScale = Vector3.one;

    ParticleSystemRenderer cachedRenderer;
    MaterialPropertyBlock properties;

    public void Configure(float alphaScale)
    {
        Configure(alphaScale, Vector3.one);
    }

    public void Configure(float alphaScale, Vector3 colorScale)
    {
        particleAlphaScale = Mathf.Max(0f, alphaScale);
        particleColorScale = new Vector3(
            Mathf.Max(0f, colorScale.x),
            Mathf.Max(0f, colorScale.y),
            Mathf.Max(0f, colorScale.z));
        Apply();
    }

    void OnEnable() => Apply();

    void OnValidate() => Apply();

    void Apply()
    {
        cachedRenderer ??= GetComponent<ParticleSystemRenderer>();
        if (cachedRenderer == null)
            return;

        properties ??= new MaterialPropertyBlock();
        cachedRenderer.GetPropertyBlock(properties);
        properties.SetFloat(ParticleAlphaScaleId, particleAlphaScale);
        properties.SetVector(
            ParticleColorScaleId,
            new Vector4(
                particleColorScale.x,
                particleColorScale.y,
                particleColorScale.z,
                1f));
        cachedRenderer.SetPropertyBlock(properties);
    }
}
