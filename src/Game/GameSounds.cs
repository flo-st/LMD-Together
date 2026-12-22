using Il2CppFMOD.Studio;
using Il2CppFMODUnity;
using LmdTogether.Core;
using UnityEngine;

namespace LmdTogether.Game;

internal static class GameSounds
{
    public const string Effort = "event:/ui/whoosh_out_small";
    public const string Hit = "event:/bike/bike_impact_front";
    public const string Select = "event:/ui/ui_select";

    private const string ImpactParameter = "impact";
    private const float Impact = 14f;

    public static void Play(string path, Vector3 position, float volume = 1f) => Start(path, position, volume);

    public static void PlayUi(string path) => Start(path, null, 1f);

    private static void Start(string path, Vector3? position, float volume)
    {
        try
        {
            EventInstance sound = RuntimeManager.CreateInstance(path);
            if (position is { } at)
            {
                sound.set3DAttributes(RuntimeUtils.To3DAttributes(at));
                sound.setParameterByName(ImpactParameter, Impact, false);
            }

            sound.setVolume(volume);
            sound.start();
            sound.release();
        }
        catch (Exception error)
        {
            Log.Failure($"Sound {path}", error);
        }
    }
}
