using LmdTogether.Audio;
using LmdTogether.Config;
using LmdTogether.Network;
using UnityEngine;
using Object = UnityEngine.Object;

namespace LmdTogether.Ghosts;

internal sealed class GhostDrone
{
    private const string PropName = "prop";
    private const int PropCount = 4;
    private const float Scale = 2.5f;
    private const float Arm = 0.11f;
    private const float PropRadius = 0.065f;
    private const float PropHeight = 0.038f;
    private const int PropSides = 8;
    private const int DiscSides = 16;
    private const float GlowSize = 0.008f;
    private const float SpinDegreesPerSecond = 2400f;
    private const float VelocitySmoothing = 0.2f;

    private static readonly Vector3[] ArmCorners =
    {
        new(1f, 0f, 1f), new(1f, 0f, -1f), new(-1f, 0f, -1f), new(-1f, 0f, 1f),
    };
    private static readonly Color Frame = new(0.13f, 0.14f, 0.16f);
    private static readonly Color Body = new(0.2f, 0.22f, 0.25f);
    private static readonly Color Motor = new(0.55f, 0.57f, 0.6f);
    private static readonly Color Lens = new(0.05f, 0.05f, 0.07f);
    private static readonly Color Front = new(0.2f, 1f, 0.3f);
    private static readonly Color Rear = new(1f, 0.15f, 0.1f);
    private static readonly Color DiscColor = new(0.6f, 0.45f, 0.35f, 0.1f);

    private static GameObject? _template;

    private readonly GameObject _root;
    private readonly Transform[] _props = new Transform[PropCount];

    private DroneSound? _sound;
    private Vector3 _lastPosition;
    private float _spin;

    public GhostDrone()
    {
        if (_template == null) _template = BuildTemplate();

        _root = Object.Instantiate(_template);
        _root.name = "TogetherGhostDrone";

        Transform root = _root.transform;
        var found = 0;

        for (var index = 0; index < root.childCount && found < PropCount; index++)
        {
            Transform child = root.GetChild(index);
            if (child.name == PropName) _props[found++] = child;
        }
    }

    public Transform? Shown => _root.activeSelf ? _root.transform : null;
    public Vector3 Velocity { get; private set; }

    public void Show(DronePose from, DronePose to, float blend, Camera? listener, TogetherSettings settings)
    {
        bool wasShown = _root.activeSelf;
        if (!wasShown) _root.SetActive(true);

        var position = Vector3.LerpUnclamped(from.Position, to.Position, blend);
        _root.transform.SetPositionAndRotation(position, Quaternion.SlerpUnclamped(from.Rotation, to.Rotation, blend));

        SpinProps();
        FollowVelocity(position, wasShown);
        PlaySound(position, listener, settings);
    }

    public void Hide()
    {
        if (_root.activeSelf) _root.SetActive(false);

        _sound?.Stop();
    }

    public void Destroy()
    {
        _sound?.Stop();
        if (_root != null) Object.Destroy(_root);
    }

    private void SpinProps()
    {
        _spin = Mathf.Repeat(_spin + SpinDegreesPerSecond * Time.deltaTime, 360f);

        for (var index = 0; index < _props.Length; index++)
        {
            _props[index].localRotation = Quaternion.Euler(0f, index % 2 == 0 ? _spin : -_spin, 0f);
        }
    }

    private void FollowVelocity(Vector3 position, bool wasShown)
    {
        float deltaTime = Time.unscaledDeltaTime;
        Vector3 moved = deltaTime > 0f ? (position - _lastPosition) / deltaTime : Vector3.zero;
        Velocity = wasShown ? Vector3.Lerp(Velocity, moved, VelocitySmoothing) : Vector3.zero;
        _lastPosition = position;
    }

    private void PlaySound(Vector3 position, Camera? listener, TogetherSettings settings)
    {
        if (!settings.PlayGhostSounds || listener == null)
        {
            _sound?.Stop();
            return;
        }

        _sound ??= new DroneSound();
        _sound.Update(position, Velocity, listener.transform, settings.GhostSoundVolume, Time.timeScale == 0f);
    }

    private static GameObject BuildTemplate()
    {
        GameObject template = Shapes.CreateTemplate("TogetherGhostDroneTemplate");
        Transform root = template.transform;
        Material frame = Shapes.Solid(Frame);
        Material motor = Shapes.Solid(Motor);
        Material disc = Shapes.Transparent(DiscColor);
        Mesh arm = Shapes.Box(new Vector3(0.018f, 0.006f, Arm));
        Mesh motorMesh = Shapes.Cylinder(0.014f, 0.02f, PropSides);
        Mesh discMesh = Shapes.Cylinder(PropRadius, 0.001f, DiscSides);

        Shapes.AddPart(root, "frame", Shapes.Box(new Vector3(0.05f, 0.012f, 0.11f)), Vector3.zero, frame);

        for (var index = 0; index < PropCount; index++)
        {
            Vector3 position = ArmCorners[index] * (Arm * 0.7071f);

            Transform armPart = Shapes.AddPart(root, "arm", arm, position * 0.5f, frame);
            armPart.localRotation = Quaternion.Euler(0f, Mathf.Atan2(position.x, position.z) * Mathf.Rad2Deg, 0f);

            Shapes.AddPart(root, "motor", motorMesh, position + Vector3.up * 0.016f, motor);

            Transform hub = new GameObject(PropName).transform;
            hub.SetParent(root, false);
            hub.localPosition = position + Vector3.up * PropHeight;
            Shapes.AddPart(hub, "disc", discMesh, Vector3.zero, disc, castsShadow: false);
        }

        Shapes.AddPart(root, "body", Shapes.Box(new Vector3(0.042f, 0.032f, 0.09f)), Vector3.up * 0.024f,
            Shapes.Solid(Body));
        Shapes.AddPart(root, "battery", Shapes.Box(new Vector3(0.036f, 0.022f, 0.066f)), Vector3.up * 0.052f,
            Shapes.Solid(Motor * 0.6f));
        Shapes.AddPart(root, "camera", Shapes.Box(new Vector3(0.024f, 0.024f, 0.022f)), new Vector3(0f, 0.022f, 0.052f),
            Shapes.Solid(Lens));

        Mesh glow = Shapes.Box(Vector3.one * GlowSize);
        Shapes.AddPart(root, "front light", glow, new Vector3(0f, 0.012f, 0.112f), Shapes.Glow(Front),
            castsShadow: false);
        Shapes.AddPart(root, "rear light", glow, new Vector3(0f, 0.012f, -0.112f), Shapes.Glow(Rear),
            castsShadow: false);

        root.localScale = Vector3.one * Scale;
        return template;
    }
}
