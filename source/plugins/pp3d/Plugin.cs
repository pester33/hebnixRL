using PPModLoader;
using UnityEngine;

namespace PP3D
{
    [PPPlugin("pester.pp3d", "PP 3D", "3.1.0")]
    public class PP3DPlugin : PPPlugin
    {
        public static Setting<KeyCode> ToggleKey, OrbitKey, ResetKey, VrKey, BodyKey;
        public static Setting<float> Thickness, Fov, Tilt, Turn, VrSize, VrDistance, Punch, RoomWidth;
        public static Setting<bool> StartOn, RoundPeople;
        public static string Root;

        void Awake()
        {
            ToggleKey = Settings.Bind("Keys", "Toggle3D", KeyCode.F9, "Turns the 3D view on and off");
            OrbitKey = Settings.Bind("Keys", "OrbitMode", KeyCode.F10, "Free look: drag to turn the camera, scroll to change the thickness");
            ResetKey = Settings.Bind("Keys", "ResetView", KeyCode.Home, "Switches between the tilted view and straight ahead");
            VrKey = Settings.Bind("Keys", "ToggleVR", KeyCode.F11, "Starts and stops VR (needs SteamVR)");
            BodyKey = Settings.Bind("Keys", "BeAPerson", KeyCode.F6, "Puts you inside the world in first person, and back out");
            Punch = Settings.Bind("Body", "PunchPower", 1f, "How hard you hit (0.5 = half, 2 = double)");
            RoomWidth = Settings.Bind("Body", "RoomWidth", 60f, "How far you can walk to each side in first person, in game units (a person is 2 tall)");
            RoundPeople = Settings.Bind("Look", "RoundPeople", true, "People get real 3D bodies with two arms and two legs");
            Thickness = Settings.Bind("Look", "Depth", 0.35f, "How thick objects are, in game units");
            Fov = Settings.Bind("Look", "FieldOfView", 40f, "Camera field of view in degrees");
            Tilt = Settings.Bind("Look", "Tilt", 12f, "How far the camera looks down, in degrees");
            Turn = Settings.Bind("Look", "Turn", 20f, "How far the camera is turned to the side, in degrees");
            StartOn = Settings.Bind("General", "StartIn3D", true, "Start the game with 3D turned on");
            VrSize = Settings.Bind("VR", "Height", 1.5f, "How tall the scene is in VR, in metres");
            VrDistance = Settings.Bind("VR", "Distance", 1.6f, "How far away the scene is in VR, in metres");
            Root = System.IO.Path.GetDirectoryName(Application.dataPath);

            var go = PluginHost.NewObject("PP 3D");
            View3D.I = go.AddComponent<View3D>();
            go.AddComponent<VrView>();
            Body.I = go.AddComponent<Body>();
            Hooks.Apply();
            Log.Info("PP 3D loaded. " + ToggleKey.Value + " = 3D, " + OrbitKey.Value + " = free look, " + BodyKey.Value + " = first person, " + VrKey.Value + " = VR.");
        }
    }
}
