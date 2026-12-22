using LmdTogether;
using LmdTogether.Config;
using LmdTogether.Core;
using LmdTogether.Game;
using MelonLoader;

[assembly: MelonInfo(typeof(TogetherMod), ModInfo.Name, ModInfo.Version, "flo-st")]
[assembly: MelonGame("Megagon Industries", "Lonely Mountains: Downhill")]

namespace LmdTogether;

internal static class ModInfo
{
    public const string Name = "LMD-Together";
    public const string Version = "1.0.0";
}

public sealed class TogetherMod : MelonMod
{
    private TogetherController? _controller;

    public override void OnInitializeMelon()
    {
        Log.Initialize(LoggerInstance);
        _controller = new TogetherController(new TogetherSettings(), HarmonyInstance);
    }

    public override void OnUpdate()
    {
        TextTyping.BeginUpdate();

        try
        {
            _controller?.Update();
        }
        finally
        {
            TextTyping.EndUpdate();
        }
    }

    public override void OnLateUpdate() => _controller?.LateUpdate();

    public override void OnGUI() => _controller?.OnGui();

    public override void OnApplicationQuit() => _controller?.Shutdown();
}
