using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace PPMultiplayer
{
    public class RemotePlayer
    {
        public string Id, Name = "Player", Item = "";
        public Color Color = new Color(1f, 0.55f, 0f);
        public Vector2 Pos, Target;
        public bool Down, WasDown, HasPos;
        public float RippleT = -10f;
        public float CamX, CamY, CamSize;
        public List<object> Mods = new List<object>();
        public string ChatText = "";
        public float ChatUntil;
        public bool IsHost;
    }

    public class ChatLine { public string Text; public Color Color; public float Time; }
    public class Ping { public Vector2 Pos; public Color Color; public string Name; public float Time; }
    public class ModWarning { public string Player; public string ModName; public string WorkshopId; public string Key; public bool IsItem; }

    public partial class MultiplayerManager : MonoBehaviour
    {
        // ---------------- config ----------------
        const string Url = "https://xjxtitrqtxkvhjgmsswb.supabase.co/rest/v1/rpc/";
        const string Key = "sb_publishable_dIqdRz3BorVgw5qJQ54-1w_CR8mfmvw";
        public const string ModName = "Multiplayer";

        public static MultiplayerManager Instance;

        // ---------------- identity ----------------
        public string MyId, MyName;
        public Color MyColor = new Color(1f, 0.55f, 0f);
        string shortId;
        int idCounter;

        // ---------------- room state ----------------
        public bool InRoom, Connecting;
        public string RoomCode = "", HostId = "", RoomTitle = "";
        public bool RoomLocked, RoomPublic;
        public int RoomMax = 8;
        public bool IsHost { get { return InRoom && HostId == MyId; } }
        long since = -1;
        bool firstTick;
        public float PingMs;
        public string Status = "";
        int failCount;

        public readonly Dictionary<string, RemotePlayer> Players = new Dictionary<string, RemotePlayer>();
        public readonly Dictionary<string, NetObject> NetObjects = new Dictionary<string, NetObject>();
        readonly HashSet<string> deletedIds = new HashSet<string>();
        readonly List<string> outbox = new List<string>();
        public readonly List<ChatLine> Chat = new List<ChatLine>();
        public readonly List<Ping> Pings = new List<Ping>();
        public readonly List<ModWarning> PendingWarnings = new List<ModWarning>();
        readonly HashSet<string> acknowledged = new HashSet<string>();
        public readonly HashSet<string> MissingItems = new HashSet<string>();

        // ---------------- settings ----------------
        public bool SyncPhysics = true, ShowNames = true, ShowCursors = true, ClearOnJoin = true, ShowChat = true;
        public int TickRate = 1; // 0 slow, 1 normal, 2 fast
        float TickInterval { get { return TickRate == 2 ? 0.1f : TickRate == 1 ? 0.15f : 0.3f; } }

        bool suppressSpawn, applyingRemote;
        string myModsJson = "[]";
        float nextModsSend, nextDestroyCheck, nextModsRebuild;
        List<KeyValuePair<string, string>> myMods = new List<KeyValuePair<string, string>>();
        public string SpectateId;
        float lastUserInput = -10f;

        // =====================================================================
        public static void Ensure()
        {
            if (Instance != null) return;
            var go = new GameObject("PP Multiplayer");
            Object.DontDestroyOnLoad(go);
            Instance = go.AddComponent<MultiplayerManager>();
        }

        static bool steamHooked, eventsHooked;
        public static void HookGameEvents()
        {
            if (!eventsHooked)
            {
                eventsHooked = true;
                try
                {
                    // persistent listeners survive map reloads (the manager lives across scenes)
                    ModdingApi.Events.OnItemSpawned.AddPersistentListener(OnItemSpawnedHandler);
                    ModdingApi.Events.OnItemActivated.AddPersistentListener(OnItemActivatedHandler);
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning("[Multiplayer] new event API failed, using legacy: " + ex.Message);
                    ModAPI.OnItemSpawned += (s, e) => OnItemSpawnedHandler(e);
                    ModAPI.OnItemActivated += (s, pb) => OnItemActivatedHandler(pb);
                }
            }
            if (!steamHooked)
            {
                steamHooked = true;
                try { Steamworks.SteamFriends.OnGameRichPresenceJoinRequested += OnSteamJoinRequested; }
                catch { }
            }
        }

        static void OnItemSpawnedHandler(UserSpawnEventArgs e) { if (Instance != null) Instance.LocalSpawned(e); }
        static void OnItemActivatedHandler(PhysicalBehaviour pb) { if (Instance != null) Instance.LocalActivated(pb); }
        static void OnSteamJoinRequested(Steamworks.Friend friend, string connect)
        {
            if (Instance != null) Instance.HandleConnectString(connect, friend.Name);
        }

        void Awake()
        {
            LoadSettings();
            string steamId = null;
            try
            {
                if (Steamworks.SteamClient.IsValid)
                {
                    steamId = Steamworks.SteamClient.SteamId.Value.ToString();
                    if (string.IsNullOrEmpty(PlayerPrefs.GetString("ppmp_name_override", "")))
                        MyName = Steamworks.SteamClient.Name;
                }
            }
            catch { }
            if (string.IsNullOrEmpty(MyName)) MyName = PlayerPrefs.GetString("ppmp_name_override", "Player" + Random.Range(1000, 9999));
            string sessionTag = RandomCode(4);
            MyId = (steamId ?? ("anon" + RandomCode(8))) + "-" + sessionTag;
            shortId = sessionTag.ToLowerInvariant();
            RebuildMyMods();
        }

        void Start()
        {
            // Launched from a Steam "Join Game" / invite while the game was closed
            try
            {
                string cl = "";
                try { cl = Steamworks.SteamApps.CommandLine ?? ""; } catch { }
                string[] args = System.Environment.GetCommandLineArgs();
                cl += " " + string.Join(" ", args);
                if (cl.Contains("+ppmp_join")) HandleConnectString(cl, "Steam");
            }
            catch { }
        }

        void OnApplicationQuit() { if (InRoom) SendLeaveNow(); }

        // =====================================================================
        //  Settings
        // =====================================================================
        public void LoadSettings()
        {
            SyncPhysics = PlayerPrefs.GetInt("ppmp_sync", 1) == 1;
            ShowNames = PlayerPrefs.GetInt("ppmp_names", 1) == 1;
            ShowCursors = PlayerPrefs.GetInt("ppmp_cursors", 1) == 1;
            ClearOnJoin = PlayerPrefs.GetInt("ppmp_clear", 1) == 1;
            ShowChat = PlayerPrefs.GetInt("ppmp_chat", 1) == 1;
            TickRate = PlayerPrefs.GetInt("ppmp_rate", 1);
            string col = PlayerPrefs.GetString("ppmp_color", "");
            Color c;
            if (col.Length > 0 && ColorUtility.TryParseHtmlString("#" + col, out c)) MyColor = c;
            else MyColor = Color.HSVToRGB(Random.value, 0.75f, 1f);
            string nm = PlayerPrefs.GetString("ppmp_name_override", "");
            if (nm.Length > 0) MyName = nm;
        }

        public void SaveSettings()
        {
            PlayerPrefs.SetInt("ppmp_sync", SyncPhysics ? 1 : 0);
            PlayerPrefs.SetInt("ppmp_names", ShowNames ? 1 : 0);
            PlayerPrefs.SetInt("ppmp_cursors", ShowCursors ? 1 : 0);
            PlayerPrefs.SetInt("ppmp_clear", ClearOnJoin ? 1 : 0);
            PlayerPrefs.SetInt("ppmp_chat", ShowChat ? 1 : 0);
            PlayerPrefs.SetInt("ppmp_rate", TickRate);
            PlayerPrefs.SetString("ppmp_color", ColorUtility.ToHtmlStringRGB(MyColor));
            PlayerPrefs.Save();
        }

        public static string RandomCode(int n)
        {
            const string a = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++) sb.Append(a[Random.Range(0, a.Length)]);
            return sb.ToString();
        }

        // =====================================================================
        //  HTTP
        // =====================================================================
        IEnumerator Rpc(string fn, string body, System.Action<object, string> done)
        {
            var req = new UnityWebRequest(Url + fn, "POST");
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("apikey", Key);
            req.timeout = 10;
            yield return req.SendWebRequest();
            string err = null;
            object res = null;
            if (req.result != UnityWebRequest.Result.Success)
            {
                err = req.error;
                if (req.downloadHandler != null && !string.IsNullOrEmpty(req.downloadHandler.text))
                {
                    var d = Json.Obj(Json.Parse(req.downloadHandler.text));
                    string m = Json.GetS(d, "message", "");
                    if (m.Length > 0) err = m;
                }
            }
            else res = Json.Parse(req.downloadHandler.text);
            req.Dispose();
            if (done != null) done(res, err);
        }

        // =====================================================================
        //  Room flow
        // =====================================================================
        public void HostRoom(string title, bool isPublic, int max)
        {
            if (InRoom || Connecting) return;
            Connecting = true; Status = "Creating room...";
            string body = "{\"p_player\":" + Json.Str(MyId) + ",\"p_name\":" + Json.Str(MyName) + ",\"p_title\":" + Json.Str(title) +
                          ",\"p_public\":" + Json.Bool(isPublic) + ",\"p_max\":" + max + ",\"p_version\":" + Json.Str(Application.version) + "}";
            StartCoroutine(Rpc("mp_create_room", body, (res, err) =>
            {
                Connecting = false;
                var d = Json.Obj(res);
                if (err != null || !Json.GetB(d, "ok")) { Status = "Couldn't create room: " + (err ?? Json.GetS(d, "error")); return; }
                EnterRoom(Json.GetS(d, "code"), true);
            }));
        }

        public void JoinRoom(string code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length < 4) { Status = "Enter a valid room code."; return; }
            if (Connecting) return;
            if (InRoom) { if (code == RoomCode) return; LeaveRoom("Switching rooms"); }
            Connecting = true; Status = "Joining " + code + "...";
            string body = "{\"p_code\":" + Json.Str(code) + ",\"p_player\":" + Json.Str(MyId) + ",\"p_name\":" + Json.Str(MyName) + "}";
            StartCoroutine(Rpc("mp_join", body, (res, err) =>
            {
                Connecting = false;
                var d = Json.Obj(res);
                if (err != null || !Json.GetB(d, "ok")) { Status = "Couldn't join: " + (err ?? Json.GetS(d, "error")); Notify(Status); return; }
                EnterRoom(Json.GetS(d, "code"), false);
            }));
        }

        void EnterRoom(string code, bool asHost)
        {
            InRoom = true;
            RoomCode = code;
            HostId = asHost ? MyId : "";
            since = -1;
            firstTick = true;
            failCount = 0;
            Players.Clear();
            NetObjects.Clear();
            deletedIds.Clear();
            outbox.Clear();
            PendingWarnings.Clear();
            MissingItems.Clear();
            nextModsSend = 0f;

            if (asHost) ShareExistingMap();
            else if (ClearOnJoin) ClearLocalSpawned();
            else ShareExistingMap();

            Status = asHost ? "Hosting room " + code : "Joined room " + code;
            AddChat("<b>" + Status + "</b> — share the code or invite Steam friends.", new Color(1f, 0.75f, 0.3f));
            Notify(Status);
            SetRichPresence();
            StartCoroutine(TickLoop());
        }

        public void LeaveRoom(string reason)
        {
            if (!InRoom) return;
            SendLeaveNow();
            InRoom = false;
            foreach (var kv in NetObjects)
            {
                if (kv.Value == null) continue;
                if (kv.Value.Remote) kv.Value.SetRemote(false);
                Object.Destroy(kv.Value);
            }
            NetObjects.Clear();
            Players.Clear();
            outbox.Clear();
            SpectateId = null;
            Status = reason ?? "Left the room";
            AddChat(Status, new Color(1f, 0.5f, 0.4f));
            Notify(Status);
            try { if (Steamworks.SteamClient.IsValid) Steamworks.SteamFriends.ClearRichPresence(); } catch { }
            RoomCode = "";
        }

        void SendLeaveNow()
        {
            string body = "{\"p_code\":" + Json.Str(RoomCode) + ",\"p_player\":" + Json.Str(MyId) + "}";
            StartCoroutine(Rpc("mp_leave", body, null));
        }

        public void UpdateRoomSettings(bool locked, bool isPublic, int max, string title)
        {
            if (!IsHost) return;
            string body = "{\"p_code\":" + Json.Str(RoomCode) + ",\"p_player\":" + Json.Str(MyId) + ",\"p_locked\":" + Json.Bool(locked) +
                          ",\"p_public\":" + Json.Bool(isPublic) + ",\"p_max\":" + max + ",\"p_title\":" + Json.Str(title) + "}";
            StartCoroutine(Rpc("mp_room_settings", body, (res, err) =>
            {
                if (err != null) Notify("Room settings failed: " + err);
            }));
        }

        public List<Dictionary<string, object>> PublicRooms = new List<Dictionary<string, object>>();
        public bool RefreshingRooms;
        public void RefreshRoomList()
        {
            if (RefreshingRooms) return;
            RefreshingRooms = true;
            StartCoroutine(Rpc("mp_list_rooms", "{}", (res, err) =>
            {
                RefreshingRooms = false;
                PublicRooms.Clear();
                var l = Json.Arr(res);
                if (l != null) foreach (var o in l) { var d = Json.Obj(o); if (d != null) PublicRooms.Add(d); }
            }));
        }

        // =====================================================================
        //  Tick
        // =====================================================================
        IEnumerator TickLoop()
        {
            string myRoom = RoomCode;
            while (InRoom && RoomCode == myRoom)
            {
                float start = Time.realtimeSinceStartup;
                int taken = Mathf.Min(outbox.Count, 64);
                var sending = outbox.GetRange(0, taken);
                outbox.RemoveRange(0, taken);

                string body = BuildTickBody(sending);
                object result = null; string error = null; bool done = false;
                StartCoroutine(Rpc("mp_tick", body, (res, err) => { result = res; error = err; done = true; }));
                while (!done) yield return null;
                if (!InRoom || RoomCode != myRoom) yield break;

                PingMs = (Time.realtimeSinceStartup - start) * 1000f;
                if (error != null)
                {
                    outbox.InsertRange(0, sending);
                    failCount++;
                    Status = "Connection trouble (" + failCount + "): " + error;
                    if (failCount > 25) { LeaveRoom("Lost connection to the server"); yield break; }
                    yield return new WaitForSecondsRealtime(0.5f);
                    continue;
                }
                failCount = 0;
                var d = Json.Obj(result);
                if (!Json.GetB(d, "ok"))
                {
                    LeaveRoom(Json.GetS(d, "error", "Room closed"));
                    yield break;
                }
                try { ProcessTick(d); }
                catch (System.Exception ex) { Debug.LogWarning("[Multiplayer] tick error: " + ex); }

                float wait = TickInterval - (Time.realtimeSinceStartup - start);
                if (wait > 0) yield return new WaitForSecondsRealtime(wait);
                else yield return null;
            }
        }

        string BuildTickBody(List<string> events)
        {
            Vector2 mouse = MouseWorld();
            Camera cam = Camera.main;
            var sb = new StringBuilder(2048);
            sb.Append("{\"p_code\":").Append(Json.Str(RoomCode));
            sb.Append(",\"p_player\":").Append(Json.Str(MyId));
            sb.Append(",\"p_name\":").Append(Json.Str(MyName));
            sb.Append(",\"p_color\":").Append(Json.Str(ColorUtility.ToHtmlStringRGB(MyColor)));
            sb.Append(",\"p_cx\":").Append(Json.Num(mouse.x));
            sb.Append(",\"p_cy\":").Append(Json.Num(mouse.y));
            sb.Append(",\"p_down\":").Append(Json.Bool(Input.GetMouseButton(0)));
            string item = "";
            try { if (CatalogBehaviour.Main != null && CatalogBehaviour.Main.SelectedItem != null) item = CatalogBehaviour.Main.SelectedItem.name; } catch { }
            sb.Append(",\"p_item\":").Append(Json.Str(item));
            if (cam != null)
                sb.Append(",\"p_cam\":[").Append(Json.Num(cam.transform.position.x)).Append(',').Append(Json.Num(cam.transform.position.y)).Append(',').Append(Json.Num(cam.orthographicSize)).Append(']');
            else sb.Append(",\"p_cam\":[]");

            // owned object transforms
            sb.Append(",\"p_state\":[");
            if (SyncPhysics)
            {
                bool first = true;
                int bodies = 0;
                foreach (var kv in NetObjects)
                {
                    var no = kv.Value;
                    if (no == null || no.Owner != MyId || no.Bodies == null || no.Bodies.Length == 0) continue;
                    bodies += no.Bodies.Length;
                    if (bodies > 900) break;
                    if (!first) sb.Append(',');
                    first = false;
                    no.AppendState(sb);
                }
            }
            sb.Append(']');

            if (Time.unscaledTime >= nextModsSend) { sb.Append(",\"p_mods\":").Append(myModsJson); nextModsSend = Time.unscaledTime + 5f; }
            else sb.Append(",\"p_mods\":null");

            sb.Append(",\"p_since\":").Append(since);
            sb.Append(",\"p_events\":[");
            for (int i = 0; i < events.Count; i++) { if (i > 0) sb.Append(','); sb.Append(events[i]); }
            sb.Append("]}");
            return sb.ToString();
        }

        void ProcessTick(Dictionary<string, object> d)
        {
            string newHost = Json.GetS(d, "host");
            if (newHost != HostId && !string.IsNullOrEmpty(HostId) && newHost == MyId) AddChat("You are now the host.", new Color(1f, 0.85f, 0.3f));
            HostId = newHost;
            RoomLocked = Json.GetB(d, "locked");
            RoomPublic = Json.GetB(d, "public");
            RoomMax = (int)Json.GetL(d, "max", 8);
            RoomTitle = Json.GetS(d, "title");

            // ---- players ----
            var seen = new HashSet<string>();
            bool someoneNew = false;
            var plist = Json.Arr(Json.Get(d, "players"));
            if (plist != null)
            {
                foreach (var po in plist)
                {
                    var p = Json.Obj(po);
                    string id = Json.GetS(p, "id");
                    if (string.IsNullOrEmpty(id) || id == MyId) continue;
                    seen.Add(id);
                    RemotePlayer rp;
                    if (!Players.TryGetValue(id, out rp))
                    {
                        rp = new RemotePlayer { Id = id };
                        Players[id] = rp;
                        someoneNew = true;
                    }
                    rp.Name = Json.GetS(p, "n", "Player");
                    Color c;
                    if (ColorUtility.TryParseHtmlString("#" + Json.GetS(p, "c", "ff8800"), out c)) rp.Color = c;
                    rp.Target = new Vector2(Json.GetF(p, "x"), Json.GetF(p, "y"));
                    if (!rp.HasPos) { rp.Pos = rp.Target; rp.HasPos = true; }
                    bool down = Json.GetB(p, "d");
                    if (down && !rp.Down) rp.RippleT = Time.unscaledTime;
                    rp.Down = down;
                    rp.Item = Json.GetS(p, "i");
                    rp.IsHost = id == HostId;
                    var cam = Json.Arr(Json.Get(p, "cam"));
                    if (cam != null && cam.Count >= 3) { rp.CamX = Json.F(cam[0]); rp.CamY = Json.F(cam[1]); rp.CamSize = Json.F(cam[2]); }
                    var mods = Json.Arr(Json.Get(p, "m"));
                    if (mods != null) { rp.Mods = mods; CheckMods(rp); }

                    if (SyncPhysics)
                    {
                        var st = Json.Arr(Json.Get(p, "s"));
                        if (st != null)
                            foreach (var eo in st)
                            {
                                var flat = Json.Arr(eo);
                                if (flat == null || flat.Count < 4) continue;
                                string oid = flat[0] as string;
                                NetObject no;
                                if (oid != null && NetObjects.TryGetValue(oid, out no) && no != null && no.Owner == id && no.Remote)
                                    no.SetTargets(flat, 1);
                            }
                    }
                }
            }
            // players that left
            var gone = new List<string>();
            foreach (var kv in Players) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var id in gone)
            {
                var rp = Players[id];
                Players.Remove(id);
                if (!firstTick) AddChat(rp.Name + " left.", new Color(1f, 0.5f, 0.4f));
                if (SpectateId == id) SpectateId = null;
                // hand their objects to the host
                foreach (var kv in NetObjects)
                {
                    var no = kv.Value;
                    if (no == null || no.Owner != id) continue;
                    no.Owner = HostId;
                    if (HostId == MyId && no.Remote) no.SetRemote(false);
                }
            }
            if (someoneNew) BroadcastMyWorld();

            // ---- events ----
            var evs = Json.Arr(Json.Get(d, "events"));
            long maxId = since;
            if (evs != null)
            {
                foreach (var eo in evs)
                {
                    var e = Json.Obj(eo);
                    long id = Json.GetL(e, "id");
                    if (id > maxId) maxId = id;
                    try { HandleEvent(Json.GetS(e, "f"), Json.GetS(e, "k"), Json.Obj(Json.Get(e, "p"))); }
                    catch (System.Exception ex) { Debug.LogWarning("[Multiplayer] event error: " + ex); }
                }
            }
            long last = Json.GetL(d, "last");
            if (since < 0 || evs == null || evs.Count < 300) since = System.Math.Max(maxId, last);
            else since = maxId;
            firstTick = false;
            SetRichPresence();
        }

        // =====================================================================
        //  Events
        // =====================================================================
        void Send(string kind, string payloadJson)
        {
            if (!InRoom) return;
            outbox.Add("{\"k\":" + Json.Str(kind) + ",\"p\":" + payloadJson + "}");
        }

        string NameOf(string id)
        {
            RemotePlayer rp;
            if (id == MyId) return MyName;
            return Players.TryGetValue(id, out rp) ? rp.Name : "Someone";
        }
        Color ColorOf(string id)
        {
            RemotePlayer rp;
            if (id == MyId) return MyColor;
            return Players.TryGetValue(id, out rp) ? rp.Color : Color.white;
        }

        void HandleEvent(string from, string kind, Dictionary<string, object> p)
        {
            switch (kind)
            {
                case "join":
                    AddChat(Json.GetS(p, "name", "Someone") + " joined!", new Color(0.5f, 1f, 0.55f));
                    Notify(Json.GetS(p, "name", "Someone") + " joined the room");
                    break;
                case "chat":
                {
                    string t = Json.GetS(p, "t");
                    if (t.Length > 200) t = t.Substring(0, 200);
                    AddChat("<b>" + Esc(NameOf(from)) + ":</b> " + Esc(t), ColorOf(from));
                    RemotePlayer rp;
                    if (Players.TryGetValue(from, out rp)) { rp.ChatText = t; rp.ChatUntil = Time.unscaledTime + 6f; }
                    break;
                }
                case "ping":
                    Pings.Add(new Ping { Pos = new Vector2(Json.GetF(p, "x"), Json.GetF(p, "y")), Color = ColorOf(from), Name = NameOf(from), Time = Time.unscaledTime });
                    break;
                case "spawn":
                {
                    string owner = Json.GetS(p, "o", from);
                    SpawnRemote(Json.GetS(p, "id"), Json.GetS(p, "a"), new Vector3(Json.GetF(p, "x"), Json.GetF(p, "y"), 0f), Json.GetF(p, "r"), Json.GetB(p, "f"), owner, from);
                    break;
                }
                case "del":
                {
                    string id = Json.GetS(p, "id");
                    deletedIds.Add(id);
                    NetObject no;
                    if (NetObjects.TryGetValue(id, out no))
                    {
                        NetObjects.Remove(id);
                        if (no != null) { no.DeletedByNetwork = true; Object.Destroy(no.gameObject); }
                    }
                    break;
                }
                case "own":
                {
                    NetObject no;
                    if (NetObjects.TryGetValue(Json.GetS(p, "id"), out no) && no != null)
                    {
                        // two grabs at the same moment: lowest player id wins, same rule on every client
                        if (Time.unscaledTime - no.LastClaimTime < 1.5f && no.LastClaimer != from && string.CompareOrdinal(from, no.LastClaimer) > 0)
                        {
                            if (no.LastClaimer == MyId) Send("own", "{\"id\":" + Json.Str(no.Id) + "}");
                            break;
                        }
                        no.LastClaimTime = Time.unscaledTime;
                        no.LastClaimer = from;
                        no.Owner = from;
                        if (SyncPhysics && !no.Remote) no.SetRemote(true);
                    }
                    break;
                }
                case "use":
                {
                    NetObject no;
                    int b = (int)Json.GetL(p, "b");
                    if (NetObjects.TryGetValue(Json.GetS(p, "id"), out no) && no != null && no.Bodies != null && b >= 0 && b < no.Bodies.Length && no.Bodies[b] != null)
                    {
                        var pb = no.Bodies[b].GetComponent<PhysicalBehaviour>();
                        if (pb != null)
                        {
                            applyingRemote = true;
                            try { pb.ForceSendUse(); } finally { applyingRemote = false; }
                        }
                    }
                    break;
                }
                case "kick":
                    if (from == HostId && Json.GetS(p, "t") == MyId) LeaveRoom("You were kicked by the host");
                    else if (from == HostId) AddChat(NameOf(Json.GetS(p, "t")) + " was kicked.", new Color(1f, 0.5f, 0.4f));
                    break;
                case "clear":
                    if (from == HostId) { ClearNetObjects(false); AddChat(NameOf(from) + " cleared the map.", new Color(1f, 0.75f, 0.3f)); }
                    break;
                case "leave":
                    break;
            }
        }

        public static string Esc(string s) { return (s ?? "").Replace("<", "‹").Replace(">", "›"); }

        public void SendChat(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            if (text.Length > 200) text = text.Substring(0, 200);
            if (text.StartsWith("/")) { RunCommand(text); return; }
            AddChat("<b>" + Esc(MyName) + ":</b> " + Esc(text), MyColor);
            Send("chat", "{\"t\":" + Json.Str(text) + "}");
        }

        void RunCommand(string text)
        {
            string[] parts = text.Split(' ');
            switch (parts[0].ToLowerInvariant())
            {
                case "/code": AddChat("Room code: <b>" + RoomCode + "</b>", Color.white); break;
                case "/clear": if (IsHost) HostClearAll(); else AddChat("Only the host can clear the map for everyone.", Color.white); break;
                case "/kick":
                    if (IsHost && parts.Length > 1)
                        foreach (var kv in Players) if (kv.Value.Name.ToLowerInvariant().StartsWith(parts[1].ToLowerInvariant())) { Kick(kv.Key); break; }
                    break;
                case "/lock": if (IsHost) UpdateRoomSettings(true, RoomPublic, RoomMax, RoomTitle); break;
                case "/unlock": if (IsHost) UpdateRoomSettings(false, RoomPublic, RoomMax, RoomTitle); break;
                default: AddChat("Commands: /code /clear /kick name /lock /unlock", Color.white); break;
            }
        }

        public void SendPing()
        {
            Vector2 m = MouseWorld();
            Pings.Add(new Ping { Pos = m, Color = MyColor, Name = MyName, Time = Time.unscaledTime });
            Send("ping", "{\"x\":" + Json.Num(m.x) + ",\"y\":" + Json.Num(m.y) + "}");
        }

        public void Kick(string id) { if (IsHost) Send("kick", "{\"t\":" + Json.Str(id) + "}"); }

        public void HostClearAll()
        {
            if (!IsHost) return;
            ClearNetObjects(true);
            Send("clear", "{}");
        }

        public void AddChat(string text, Color c)
        {
            Chat.Add(new ChatLine { Text = text, Color = c, Time = Time.unscaledTime });
            if (Chat.Count > 60) Chat.RemoveAt(0);
        }

        public void Notify(string msg) { try { ModdingApi.Notify("<color=#ffae42>[Multiplayer]</color> " + msg); } catch { } }

        // =====================================================================
        //  Object sync
        // =====================================================================
        string NewNetId() { idCounter++; return shortId + ":" + idCounter; }

        NetObject Track(GameObject go, string id, string asset, string owner)
        {
            var no = go.GetComponent<NetObject>();
            if (no == null) no = go.AddComponent<NetObject>();
            no.Id = id; no.Asset = asset; no.Owner = owner;
            no.Init();
            NetObjects[id] = no;
            return no;
        }

        void LocalSpawned(UserSpawnEventArgs e)
        {
            if (suppressSpawn || !InRoom || e == null || e.Instance == null) return;
            if (e.SpawnableAsset == null) { AddChat("Contraptions aren't synced yet — only items from the catalog are.", Color.white); return; }
            if (e.Instance.GetComponent<NetObject>() != null) return;
            var no = Track(e.Instance, NewNetId(), e.SpawnableAsset.name, MyId);
            Send("spawn", SpawnPayload(no));
        }

        string SpawnPayload(NetObject no)
        {
            Transform t = no.transform;
            return "{\"id\":" + Json.Str(no.Id) + ",\"a\":" + Json.Str(no.Asset) + ",\"o\":" + Json.Str(no.Owner) +
                   ",\"x\":" + Json.Num(t.position.x) + ",\"y\":" + Json.Num(t.position.y) + ",\"r\":" + Json.Num(t.eulerAngles.z) +
                   ",\"f\":" + Json.Bool(t.localScale.x < 0f) + "}";
        }

        void SpawnRemote(string id, string assetName, Vector3 pos, float rot, bool flipped, string owner, string from)
        {
            if (string.IsNullOrEmpty(id) || NetObjects.ContainsKey(id) || deletedIds.Contains(id)) return;
            SpawnableAsset asset = null;
            try { if (CatalogBehaviour.Main != null) asset = CatalogBehaviour.Main.GetSpawnable(assetName); } catch { }
            if (asset == null) try { asset = ModAPI.FindSpawnable(assetName); } catch { }
            if (asset == null)
            {
                if (MissingItems.Add(assetName))
                {
                    var w = new ModWarning { Player = NameOf(from), ModName = assetName, Key = "item|" + assetName, IsItem = true };
                    if (!acknowledged.Contains(w.Key)) PendingWarnings.Add(w);
                    AddChat(NameOf(from) + " spawned \"" + Esc(assetName) + "\" — you don't have the mod for it.", new Color(1f, 0.6f, 0.3f));
                }
                return;
            }
            GameObject go = null;
            suppressSpawn = true;
            try
            {
                bool f = flipped;
                // the game clones whatever is selected instead of the item it's given, so select it for a moment
                var selected = CatalogBehaviour.Main.SelectedItem;
                CatalogBehaviour.Main.SelectedItem = asset;
                try { go = CatalogBehaviour.Main.PerformInstantiation(asset, pos, ref f, rot); }
                finally { CatalogBehaviour.Main.SelectedItem = selected; }
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[Multiplayer] spawn fallback for " + assetName + ": " + ex.Message);
                try { go = Object.Instantiate(asset.Prefab, pos, Quaternion.Euler(0, 0, rot)); } catch { }
            }
            finally { suppressSpawn = false; }
            if (go == null) return;
            var no = Track(go, id, assetName, owner);
            if (SyncPhysics && owner != MyId) no.SetRemote(true);
        }

        void LocalActivated(PhysicalBehaviour pb)
        {
            if (applyingRemote || !InRoom || pb == null) return;
            // only things the local player activated (not wire/sensor chains, which every client runs itself)
            if (Time.unscaledTime - lastUserInput > 0.25f) return;
            var no = pb.GetComponentInParent<NetObject>();
            if (no == null) return;
            if (Time.unscaledTime - no.LastUseSent < 0.12f) return;
            no.LastUseSent = Time.unscaledTime;
            int idx = no.IndexOf(pb.rigidbody);
            if (idx < 0) return;
            Send("use", "{\"id\":" + Json.Str(no.Id) + ",\"b\":" + idx + "}");
        }

        void Claim(NetObject no)
        {
            if (no == null || no.Owner == MyId) return;
            no.Owner = MyId;
            no.LastClaimTime = Time.unscaledTime;
            no.LastClaimer = MyId;
            if (no.Remote) no.SetRemote(false);
            Send("own", "{\"id\":" + Json.Str(no.Id) + "}");
        }

        void BroadcastMyWorld()
        {
            foreach (var kv in NetObjects)
                if (kv.Value != null && kv.Value.Owner == MyId) Send("spawn", SpawnPayload(kv.Value));
        }

        void ShareExistingMap()
        {
            try
            {
                var list = new List<GameObject>(CatalogBehaviour.SpawnedGameObjects);
                foreach (var go in list)
                {
                    if (go == null || go.GetComponent<NetObject>() != null) continue;
                    var si = go.GetComponent<SerialiseInstructions>();
                    if (si == null || si.OriginalSpawnableAsset == null) continue;
                    var no = Track(go, NewNetId(), si.OriginalSpawnableAsset.name, MyId);
                    Send("spawn", SpawnPayload(no));
                }
            }
            catch (System.Exception ex) { Debug.LogWarning("[Multiplayer] share map: " + ex.Message); }
        }

        void ClearLocalSpawned()
        {
            try
            {
                var list = new List<GameObject>(CatalogBehaviour.SpawnedGameObjects);
                foreach (var go in list) if (go != null) Object.Destroy(go);
            }
            catch { }
        }

        void ClearNetObjects(bool announceNothing)
        {
            foreach (var kv in NetObjects)
            {
                deletedIds.Add(kv.Key);
                if (kv.Value != null) { kv.Value.DeletedByNetwork = true; Object.Destroy(kv.Value.gameObject); }
            }
            NetObjects.Clear();
        }

        void CheckDestroyed()
        {
            List<string> dead = null;
            foreach (var kv in NetObjects)
            {
                if (kv.Value == null || kv.Value.gameObject == null)
                {
                    if (dead == null) dead = new List<string>();
                    dead.Add(kv.Key);
                }
            }
            if (dead == null) return;
            foreach (var id in dead)
            {
                NetObjects.Remove(id);
                if (deletedIds.Add(id)) Send("del", "{\"id\":" + Json.Str(id) + "}");
            }
        }

        // =====================================================================
        //  Mods check
        // =====================================================================
        public List<KeyValuePair<string, string>> MyMods { get { return myMods; } }

        public void RebuildMyMods()
        {
            myMods = new List<KeyValuePair<string, string>>();
            try
            {
                foreach (var p in PPModLoader.PluginHost.All)
                    if (p.Running && p.Id != MultiplayerPlugin.Guid) myMods.Add(new KeyValuePair<string, string>(p.Name + " " + p.Version, p.Id));
            }
            catch { }
            try
            {
                // mods from PPModLoader (or any other loader the game knows about)
                foreach (var m in ModLoaderRegistry.Mods)
                    if (m != null && m.Info != null && m.IsEnabled && m.Info.Name != ModName) myMods.Add(new KeyValuePair<string, string>(m.Info.Name, ""));
            }
            catch { }
            var sb = new StringBuilder("[");
            for (int i = 0; i < myMods.Count && i < 120; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"n\":").Append(Json.Str(myMods[i].Key)).Append(",\"id\":").Append(Json.Str(myMods[i].Value)).Append('}');
            }
            sb.Append(']');
            myModsJson = sb.ToString();
        }

        public bool HasMod(string name, string id)
        {
            foreach (var kv in myMods)
            {
                if (!string.IsNullOrEmpty(id) && kv.Value == id) return true;
                if (string.IsNullOrEmpty(id) && kv.Key == name) return true;
            }
            return false;
        }

        public List<ModWarning> MissingFrom(RemotePlayer rp)
        {
            var res = new List<ModWarning>();
            if (rp.Mods == null) return res;
            foreach (var o in rp.Mods)
            {
                var m = Json.Obj(o);
                if (m == null) continue;
                string n = Json.GetS(m, "n"), id = Json.GetS(m, "id");
                if (n == ModName || id == MultiplayerPlugin.Guid || HasMod(n, id)) continue;
                res.Add(new ModWarning { Player = rp.Name, ModName = n, WorkshopId = id, Key = "mod|" + (id.Length > 0 ? id : n) });
            }
            return res;
        }

        public List<string> ExtraVs(RemotePlayer rp)
        {
            var res = new List<string>();
            foreach (var kv in myMods)
            {
                bool found = false;
                if (rp.Mods != null)
                    foreach (var o in rp.Mods)
                    {
                        var m = Json.Obj(o);
                        if (m == null) continue;
                        string id = Json.GetS(m, "id");
                        if ((kv.Value.Length > 0 && id == kv.Value) || Json.GetS(m, "n") == kv.Key) { found = true; break; }
                    }
                if (!found) res.Add(kv.Key);
            }
            return res;
        }

        void CheckMods(RemotePlayer rp)
        {
            foreach (var w in MissingFrom(rp))
            {
                if (acknowledged.Contains(w.Key)) continue;
                bool already = false;
                foreach (var p in PendingWarnings) if (p.Key == w.Key) { already = true; break; }
                if (!already) PendingWarnings.Add(w);
            }
        }

        public void Acknowledge(ModWarning w) { acknowledged.Add(w.Key); PendingWarnings.Remove(w); }
        public void AcknowledgeAll() { foreach (var w in PendingWarnings) acknowledged.Add(w.Key); PendingWarnings.Clear(); }

        public void OpenWorkshop(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            string url = "https://steamcommunity.com/sharedfiles/filedetails/?id=" + id;
            try
            {
                if (Steamworks.SteamClient.IsValid && Steamworks.SteamUtils.IsOverlayEnabled) { Steamworks.SteamFriends.OpenWebOverlay(url, false); return; }
            }
            catch { }
            Application.OpenURL("steam://url/CommunityFilePage/" + id);
        }

        // =====================================================================
        //  Steam
        // =====================================================================
        void HandleConnectString(string connect, string from)
        {
            if (string.IsNullOrEmpty(connect)) return;
            int i = connect.IndexOf("+ppmp_join");
            if (i < 0) return;
            string rest = connect.Substring(i + "+ppmp_join".Length).Trim();
            string code = rest.Split(' ', '"')[0].Trim();
            if (code.Length < 4) return;
            AddChat("Joining " + code + " from " + Esc(from) + "'s invite...", new Color(0.6f, 0.8f, 1f));
            JoinRoom(code);
        }

        float nextPresence;
        void SetRichPresence()
        {
            if (Time.unscaledTime < nextPresence) return;
            nextPresence = Time.unscaledTime + 10f;
            try
            {
                if (!Steamworks.SteamClient.IsValid || !InRoom) return;
                Steamworks.SteamFriends.SetRichPresence("connect", "+ppmp_join " + RoomCode);
                Steamworks.SteamFriends.SetRichPresence("status", "Multiplayer room (" + (Players.Count + 1) + "/" + RoomMax + ")");
            }
            catch { }
        }

        public List<Steamworks.Friend> Friends = new List<Steamworks.Friend>();
        public void RefreshFriends()
        {
            Friends.Clear();
            try
            {
                if (!Steamworks.SteamClient.IsValid) return;
                var playing = new List<Steamworks.Friend>();
                var online = new List<Steamworks.Friend>();
                foreach (var f in Steamworks.SteamFriends.GetFriends())
                {
                    if (f.IsPlayingThisGame) playing.Add(f);
                    else if (f.IsOnline) online.Add(f);
                }
                Friends.AddRange(playing);
                Friends.AddRange(online);
            }
            catch (System.Exception ex) { Debug.LogWarning("[Multiplayer] friends: " + ex.Message); }
        }

        public void InviteFriend(Steamworks.Friend f)
        {
            if (!InRoom) { Notify("Host or join a room first."); return; }
            try
            {
                bool ok = f.InviteToGame("+ppmp_join " + RoomCode);
                AddChat(ok ? "Steam invite sent to " + Esc(f.Name) + "." : "Steam couldn't send the invite to " + Esc(f.Name) + ".", new Color(0.6f, 0.8f, 1f));
            }
            catch (System.Exception ex) { AddChat("Steam invite failed: " + ex.Message, Color.red); }
        }

        public void OpenSteamFriends()
        {
            try { if (Steamworks.SteamClient.IsValid) Steamworks.SteamFriends.OpenOverlay("friends"); } catch { }
        }

        public bool SteamOk { get { try { return Steamworks.SteamClient.IsValid; } catch { return false; } } }

        // =====================================================================
        //  Frame update
        // =====================================================================
        public static Vector2 MouseWorld()
        {
            var cam = Camera.main;
            if (cam == null) return Vector2.zero;
            return cam.ScreenToWorldPoint(Input.mousePosition);
        }

        void Update()
        {
            if (Input.anyKeyDown || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) lastUserInput = Time.unscaledTime;
            HandleInput();

            if (Time.unscaledTime > nextModsRebuild) { nextModsRebuild = Time.unscaledTime + 4f; RebuildMyMods(); }
            if (!InRoom) return;

            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 14f);
            foreach (var kv in Players) kv.Value.Pos = Vector2.Lerp(kv.Value.Pos, kv.Value.Target, k);

            if (Time.unscaledTime > nextDestroyCheck) { nextDestroyCheck = Time.unscaledTime + 0.2f; CheckDestroyed(); }

            // grabbing someone else's object takes ownership so you can throw it around
            if (Input.GetMouseButtonDown(0) && !MouseOverUi() && SyncPhysics)
            {
                var hits = Physics2D.OverlapPointAll(MouseWorld());
                foreach (var h in hits)
                {
                    var no = h.GetComponentInParent<NetObject>();
                    if (no != null && no.Owner != MyId) Claim(no);
                }
            }

            if (!string.IsNullOrEmpty(SpectateId))
            {
                RemotePlayer rp;
                if (Players.TryGetValue(SpectateId, out rp))
                {
                    try { Global.CameraPosition = Vector3.Lerp(Global.CameraPosition, new Vector3(rp.Pos.x, rp.Pos.y, Global.CameraPosition.z), k); } catch { }
                    if (Input.anyKeyDown && !Input.GetMouseButtonDown(0)) SpectateId = null;
                }
                else SpectateId = null;
            }

            Pings.RemoveAll(pg => Time.unscaledTime - pg.Time > 4f);
        }

        void FixedUpdate()
        {
            if (!InRoom || !SyncPhysics) return;
            foreach (var kv in NetObjects)
                if (kv.Value != null && kv.Value.Remote) kv.Value.Follow(0.35f);
        }
    }
}
