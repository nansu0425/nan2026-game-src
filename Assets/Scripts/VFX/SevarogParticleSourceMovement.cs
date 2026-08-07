using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(ParticleSystem))]
public sealed class SevarogParticleSourceMovement : MonoBehaviour
{
    [SerializeField] AnimationCurve scaleX = AnimationCurve.Constant(0f, 1f, 1f);
    [SerializeField] AnimationCurve scaleY = AnimationCurve.Constant(0f, 1f, 1f);
    [SerializeField] AnimationCurve scaleZ = AnimationCurve.Constant(0f, 1f, 1f);

    ParticleSystem particles;
    ParticleSystem.Particle[] buffer;
    Vector3 previousPosition;

    public void Configure(AnimationCurve x, AnimationCurve y, AnimationCurve z)
    {
        scaleX = x ?? AnimationCurve.Constant(0f, 1f, 1f);
        scaleY = y ?? AnimationCurve.Constant(0f, 1f, 1f);
        scaleZ = z ?? AnimationCurve.Constant(0f, 1f, 1f);
    }

    void OnEnable()
    {
        particles ??= GetComponent<ParticleSystem>();
        previousPosition = transform.position;
    }

    void LateUpdate()
    {
        Vector3 currentPosition = transform.position;
        Vector3 frameDelta = currentPosition - previousPosition;
        previousPosition = currentPosition;
        if (frameDelta.sqrMagnitude <= 0f || particles == null)
            return;

        int capacity = Mathf.Max(1, particles.main.maxParticles);
        if (buffer == null || buffer.Length < capacity)
            buffer = new ParticleSystem.Particle[capacity];
        int count = particles.GetParticles(buffer);
        float twoFrames = Time.deltaTime * 2f;
        for (int i = 0; i < count; i++)
        {
            float age = buffer[i].startLifetime - buffer[i].remainingLifetime;
            if (age <= twoFrames)
                continue;
            float relativeTime = buffer[i].startLifetime > 0f
                ? Mathf.Clamp01(age / buffer[i].startLifetime)
                : 1f;
            Vector3 scale = new(
                scaleX.Evaluate(relativeTime),
                scaleY.Evaluate(relativeTime),
                scaleZ.Evaluate(relativeTime));
            buffer[i].position += Vector3.Scale(frameDelta, scale);
        }
        particles.SetParticles(buffer, count);
    }
}
