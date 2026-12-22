using Il2CppMegagon.Downhill;
using Il2CppMegagon.Downhill.Cameras;
using Il2CppMegagon.Downhill.Managers;
using UnityEngine;

namespace LmdTogether.Game;

internal static class GameCameras
{
    public static PlayCamera? Play
    {
        get
        {
            CameraManager? cameras = Manager<CameraManager>.prop_T_0;
            return cameras != null ? cameras.field_Private_PlayCamera_0 : null;
        }
    }

    public static Camera? Menu
    {
        get
        {
            CameraManager? cameras = Manager<CameraManager>.prop_T_0;
            MenuCamera? camera = cameras != null ? cameras.field_Private_MenuCamera_0 : null;
            return camera != null ? camera.prop_Camera_0 : null;
        }
    }
}
