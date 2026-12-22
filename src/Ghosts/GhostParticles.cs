using Il2CppMegagon.Downhill.Effects;
using LmdTogether.Game;
using LmdTogether.Network;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace LmdTogether.Ghosts;

internal sealed class GhostParticles
{
    private const int MaxBurst = 64;
    private const float TopSpeed = 20f;
    private const float InheritedVelocity = 0.3f;

    private readonly ParticleSystem? _source;
    private readonly GroundStyle? _style;
    private readonly Transform? _follow;
    private readonly Vector3 _offset;
    private readonly Quaternion _rotationOffset;
    private readonly bool _isOwned;

    private ParticleSystem _particles;
    private Transform _transform;
    private int _lastTotal = -1;
    private Color32 _color = Color.white;
    private bool _isCopiedAfterUse;

    private GhostParticles(
        ParticleSystem particles,
        ParticleSystem? source = null,
        GroundStyle? style = null,
        Transform? follow = null,
        Vector3 offset = default,
        Quaternion rotationOffset = default)
    {
        _particles = particles;
        _transform = particles.transform;
        _source = source;
        _style = style;
        _follow = follow;
        _offset = offset;
        _rotationOffset = rotationOffset;
        _isOwned = source != null;

        StartSilent(particles);
    }

    public static GhostParticles Use(ParticleSystem particles) => new(particles);

    public static GhostParticles? CloneFrom(ParticleSystem? source, Transform localBike, Transform ghostBike)
    {
        if (source == null) return null;

        ParticleSystem particles = Copy(source);

        Transform sourceTransform = source.transform;
        Vector3 offset = localBike.InverseTransformPoint(sourceTransform.position);
        Quaternion rotationOffset = Quaternion.Inverse(localBike.rotation) * sourceTransform.rotation;
        return new GhostParticles(particles, source, GroundStyle.Find(source), ghostBike, offset, rotationOffset);
    }

    public void Follow()
    {
        if (_follow == null) return;

        _transform.SetPositionAndRotation(_follow.TransformPoint(_offset), _follow.rotation * _rotationOffset);
    }

    public void Emit(GroundParticles particles, Vector3 bikeVelocity, bool isShown)
    {
        if (isShown) CopyAgainOnceUsed();

        if (particles.HasColor) _color = particles.Color;

        int births = _lastTotal < 0 ? 0 : (particles.Total - _lastTotal) & GroundParticles.TotalMask;
        _lastTotal = particles.Total;
        if (isShown) Emit(births, _color, bikeVelocity);
    }

    public void Emit(int count, Color32 color = default, Vector3 bikeVelocity = default)
    {
        count = Math.Min(count, MaxBurst);
        if (count <= 0 || !_particles.gameObject.activeInHierarchy) return;

        if (!_particles.isPlaying) _particles.Play(true);

        if (_style is not { } style)
        {
            _particles.Emit(count);
            return;
        }

        float speed = bikeVelocity.magnitude;
        float startSpeed = style.StartSpeed(speed);
        Vector3 backwards = speed > 0.01f ? -bikeVelocity / speed : Vector3.zero;
        var emit = default(ParticleSystem.EmitParams);
        emit.m_StartSizeSet = true;
        emit.m_StartColorSet = true;
        emit.m_VelocitySet = true;

        for (var index = 0; index < count; index++)
        {
            var particle = default(ParticleSystem.Particle);
            particle.m_StartSize = Vector3.one * style.Size.Evaluate(Random.value);
            particle.m_StartColor = style.Vary(color);
            Vector3 direction = (Vector3.up + backwards * 0.5f + Random.insideUnitSphere * 0.5f).normalized;
            particle.m_Velocity = direction * startSpeed + bikeVelocity * InheritedVelocity;
            emit.m_Particle = particle;

            _particles.Emit(emit, 1);
        }
    }

    public void Destroy()
    {
        if (_isOwned && _particles != null) VisualCloner.Destroy(_particles.gameObject);
    }

    private static void StartSilent(ParticleSystem particles)
    {
        VisualCloner.Silence(particles);
        particles.Play(true);
    }

    private static ParticleSystem Copy(ParticleSystem source)
    {
        GameObject clone = VisualCloner.Clone(source.gameObject, $"{source.name}_Ghost");
        ParticleSystem particles = clone.GetComponent<ParticleSystem>();
        clone.SetActive(true);
        clone.transform.localScale = source.transform.lossyScale;
        return particles;
    }

    private void CopyAgainOnceUsed()
    {
        if (_isCopiedAfterUse || _source == null || _source.particleCount == 0) return;

        _isCopiedAfterUse = true;

        ParticleSystem particles = Copy(_source);

        VisualCloner.Destroy(_particles.gameObject);
        _particles = particles;
        _transform = particles.transform;

        StartSilent(particles);
        Follow();
    }

    private sealed record GroundStyle(AnimationCurve Size, AnimationCurve? Speed, Vector3 ColorVariance)
    {
        private static readonly Dictionary<int, GroundStyle?> Styles = new();
        private static int _scannedFrame = -1;

        private bool IsSpeedNormalized { get; } = Speed is { length: > 0 } && Speed.keys[Speed.length - 1].time <= 1f;

        public static GroundStyle? Find(ParticleSystem source)
        {
            int id = source.GetInstanceID();
            if (Styles.TryGetValue(id, out GroundStyle? style)) return style;

            if (Time.frameCount != _scannedFrame)
            {
                _scannedFrame = Time.frameCount;
                ScanScene();
            }

            Styles.TryAdd(id, null);
            return Styles[id];
        }

        public float StartSpeed(float bikeSpeed)
        {
            if (Speed is not { length: > 0 }) return 1f;

            return Speed.Evaluate(IsSpeedNormalized ? Mathf.Clamp01(bikeSpeed / TopSpeed) : bikeSpeed);
        }

        public Color32 Vary(Color32 color)
        {
            Color.RGBToHSV(color, out float hue, out float saturation, out float value);

            hue = Mathf.Repeat(hue + Random.Range(-ColorVariance.x, ColorVariance.x), 1f);
            saturation = Mathf.Clamp01(saturation + Random.Range(-ColorVariance.y, ColorVariance.y));
            value = Mathf.Clamp01(value + Random.Range(-ColorVariance.z, ColorVariance.z));
            return Color.HSVToRGB(hue, saturation, value);
        }

        private static void ScanScene()
        {
            Styles.Clear();

            foreach (DustGroundParticles dust in Object.FindObjectsOfType<DustGroundParticles>())
            {
                Add(dust.m_particleSystem, dust.m_size, dust.m_startSpeedByVelocity,
                    new Vector3(dust.m_colorVarianceH, dust.m_colorVarianceS, dust.m_colorVarianceV));
            }

            foreach (SolidGroundParticles solid in Object.FindObjectsOfType<SolidGroundParticles>())
            {
                Add(solid.m_particleSystem, solid.m_size, solid.m_startSpeedByVelocity,
                    new Vector3(solid.m_colorVarianceH, solid.m_colorVarianceS, solid.m_colorVarianceV));
            }
        }

        private static void Add(ParticleSystem? particles, AnimationCurve size, AnimationCurve? speed, Vector3 variance)
        {
            if (particles != null) Styles[particles.GetInstanceID()] = new GroundStyle(size, speed, variance);
        }
    }
}
