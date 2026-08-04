using UnityEngine;

/// <summary>
/// Lightweight, procedural bell-contact flash and metal sparks. It avoids the
/// shared hit-impact prefab because that effect also contains blood particles.
/// </summary>
public sealed class MonkTempleBellImpactVfx : MonoBehaviour
{
    const float Lifetime = 0.45f;

    Material runtimeMaterial;
    Texture2D runtimeTexture;

    public static void Play(Vector3 position, Vector3 hitDirection)
    {
        GameObject effectObject = new("MonkTempleBellImpactVfx")
        {
            hideFlags = HideFlags.DontSave
        };
        effectObject.transform.position = position;
        MonkTempleBellImpactVfx effect =
            effectObject.AddComponent<MonkTempleBellImpactVfx>();
        effect.Initialize(hitDirection);
    }

    void Initialize(Vector3 hitDirection)
    {
        Shader shader = Shader.Find("Sprites/Default");
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
        {
            Destroy(gameObject);
            return;
        }

        runtimeMaterial = new Material(shader)
        {
            name = "MonkTempleBellImpact_Runtime",
            hideFlags = HideFlags.DontSave
        };
        runtimeTexture = CreateSoftParticleTexture();
        runtimeMaterial.mainTexture = runtimeTexture;

        CreateFlash();
        CreateSparks(hitDirection);
        Destroy(gameObject, Lifetime);
    }

    void CreateFlash()
    {
        ParticleSystem flash = CreateParticleSystem(
            "BellContactFlash",
            ParticleSystemRenderMode.Billboard);
        ParticleSystem.MainModule main = flash.main;
        main.startLifetime = 0.09f;
        main.startSpeed = 0f;
        main.startSize = 0.42f;
        main.startColor = new Color(1f, 0.82f, 0.24f, 0.95f);
        main.maxParticles = 2;

        ParticleSystem.EmitParams emit = new()
        {
            position = Vector3.zero,
            startLifetime = 0.09f,
            startSize = 0.42f,
            startColor = new Color(1f, 0.82f, 0.24f, 0.95f)
        };
        flash.Emit(emit, 1);
        flash.Play(false);
    }

    void CreateSparks(Vector3 hitDirection)
    {
        ParticleSystem sparks = CreateParticleSystem(
            "BellMetalSparks",
            ParticleSystemRenderMode.Stretch);
        ParticleSystem.MainModule main = sparks.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.065f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.46f, 0.04f, 1f),
            new Color(1f, 0.92f, 0.35f, 1f));
        main.gravityModifier = 0.45f;
        main.maxParticles = 24;

        ParticleSystemRenderer sparkRenderer =
            sparks.GetComponent<ParticleSystemRenderer>();
        sparkRenderer.lengthScale = 0.38f;
        sparkRenderer.velocityScale = 0.12f;

        hitDirection.y = 0f;
        if (hitDirection.sqrMagnitude <= 0.0001f)
            hitDirection = Vector3.forward;
        hitDirection.Normalize();

        for (int index = 0; index < 14; index++)
        {
            Vector3 randomDirection = Random.onUnitSphere;
            randomDirection.y = Mathf.Abs(randomDirection.y) + 0.15f;
            Vector3 direction =
                (randomDirection + hitDirection * 0.55f).normalized;
            ParticleSystem.EmitParams emit = new()
            {
                position = Vector3.zero,
                velocity = direction * Random.Range(2.2f, 5.2f),
                startLifetime = Random.Range(0.14f, 0.28f),
                startSize = Random.Range(0.025f, 0.065f),
                startColor = Color.Lerp(
                    new Color(1f, 0.4f, 0.02f, 1f),
                    new Color(1f, 0.95f, 0.42f, 1f),
                    Random.value)
            };
            sparks.Emit(emit, 1);
        }
        sparks.Play(false);
    }

    ParticleSystem CreateParticleSystem(
        string objectName,
        ParticleSystemRenderMode renderMode)
    {
        GameObject child = new(objectName);
        child.transform.SetParent(transform, false);
        ParticleSystem particles = child.AddComponent<ParticleSystem>();
        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = particles.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.3f;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.stopAction = ParticleSystemStopAction.None;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = particles.shape;
        shape.enabled = false;

        ParticleSystemRenderer particleRenderer =
            child.GetComponent<ParticleSystemRenderer>();
        particleRenderer.renderMode = renderMode;
        particleRenderer.sharedMaterial = runtimeMaterial;
        particleRenderer.shadowCastingMode =
            UnityEngine.Rendering.ShadowCastingMode.Off;
        particleRenderer.receiveShadows = false;
        particleRenderer.sortingOrder = 100;
        return particles;
    }

    void OnDestroy()
    {
        if (runtimeMaterial != null)
            Destroy(runtimeMaterial);
        if (runtimeTexture != null)
            Destroy(runtimeTexture);
    }

    static Texture2D CreateSoftParticleTexture()
    {
        const int size = 32;
        Texture2D texture = new(
            size,
            size,
            TextureFormat.RGBA32,
            false,
            true)
        {
            name = "MonkTempleBellImpactSoftParticle_Runtime",
            hideFlags = HideFlags.DontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 point = new(
                    (x + 0.5f) / size * 2f - 1f,
                    (y + 0.5f) / size * 2f - 1f);
                float alpha = Mathf.Pow(
                    Mathf.Clamp01(1f - point.magnitude),
                    1.7f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }
}
