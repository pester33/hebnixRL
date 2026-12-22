using PPModLoader;
using UnityEngine;

namespace PPMultiplayer
{
    [PPPlugin(Guid, "Multiplayer", "1.1.0")]
    public class MultiplayerPlugin : PPPlugin
    {
        public const string Guid = "pester.ppmultiplayer";
        public static Setting<KeyCode> MenuKey, ChatKey, PingKey;

        void Awake()
        {
            MenuKey = Settings.Bind("Keys", "OpenMenu", KeyCode.F8, "Opens the Multiplayer menu");
            ChatKey = Settings.Bind("Keys", "Chat", KeyCode.Return, "Opens chat while in a room");
            PingKey = Settings.Bind("Keys", "Ping", KeyCode.BackQuote, "Pings the spot under your cursor");
            MultiplayerManager.Ensure();
            MultiplayerManager.HookGameEvents();
            Log.Info("Multiplayer loaded. Press " + MenuKey.Value + " in game.");
        }
    }
}
