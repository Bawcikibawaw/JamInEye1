using System;
using FishNet;
using FishNet.Managing;
using FishNet.Transporting;
using UnityEngine;

/// <summary>
/// Cross-platform (Windows, macOS, Android, iOS) Safe-Area HUD for JamInEye Dedicated Server Multiplayer.
/// Includes:
/// - Dedicated Server & Client connection panel (IP + Port, UDP/TCP transport selector, LAN IP display)
/// - Live Scoreboard, Timer, Asymmetric Role Badge (Shadow Orb vs Light Orb), HP & Overcharge bars
/// - Live RTT (ms) + 150 ms Latency Simulator toggle
/// - Touch-friendly Cheat Test drawer (C/X/T/G)
/// - On-screen Virtual Joystick for mobile (iOS & Android) shadow/sunlight swimming
/// </summary>
public class MultiplayerHud : MonoBehaviour
{
    [Header("Mode")]
    public bool allowListenHostButton = true; // True on Listen branch; False on Dedicated branch
    public bool showTouchJoystickOnDesktop = false;

    private string _address = "127.0.0.1";
    private ushort _port = 7770;
    private bool _useBayouTcp;
    private bool _showCheatsDrawer;

    // Unity Relay Join Code state (Part B Listen Server +5 Bonus)
    private string _joinCodeInput = "";
    private string _activeJoinCode = "";
    private bool _relayBusy;
    private string _relayStatus = "";

    private NetworkManager _boundNm;
    private LocalConnectionState _clientState = LocalConnectionState.Stopped;
    private LocalConnectionState _serverState = LocalConnectionState.Stopped;
    private bool _userCancelledConnect;
    private bool _showHostLeftPopup;

    // Flash banner state
    private string _flashText = "";
    private Color _flashColor = Color.yellow;
    private float _flashUntil = -1f;

    // Virtual joystick touch state (Android & iOS)
    private int _joystickTouchId = -1;
    private Vector2 _joystickKnobNormalized;
    private Rect _joystickScreenRect;

    private Texture2D _whiteTex;
    private GUIStyle _boxStyle;
    private GUIStyle _labelStyle;
    private GUIStyle _boldLabelStyle;
    private GUIStyle _buttonStyle;
    private GUIStyle _textFieldStyle;
    private GUIStyle _scoreStyle;
    private GUIStyle _bannerStyle;

    private void Awake()
    {
        _whiteTex = new Texture2D(1, 1);
        _whiteTex.SetPixel(0, 0, Color.white);
        _whiteTex.Apply();

        _address = PlayerPrefs.GetString("JamInEye_LastServerIP", "127.0.0.1");
        _useBayouTcp = PlayerPrefs.GetInt("JamInEye_UseBayouTcp", 0) == 1;

#if UNITY_WEBGL && !UNITY_EDITOR
        // Auto-fill the AWS server IP from the URL the iPhone opened (e.g. http://<AWS_IP>:8080)
        try
        {
            if (!string.IsNullOrEmpty(Application.absoluteURL))
            {
                Uri uri = new Uri(Application.absoluteURL);
                if (!string.IsNullOrEmpty(uri.Host))
                    _address = uri.Host;
            }
        }
        catch { }
        _useBayouTcp = true;
        showTouchJoystickOnDesktop = true;
#endif

        NetworkGameState.OnBannerFlash += HandleBanner;
        NetworkSlimePlayer.OnLocalFeedback += HandleBanner;
    }

    private void Start()
    {
        TryBindNetworkManager();
    }

    private void TryBindNetworkManager()
    {
        if (_boundNm != null) return;
        _boundNm = InstanceFinder.NetworkManager;
        if (_boundNm == null) return;

        _boundNm.ClientManager.OnClientConnectionState += HandleClientConnectionState;
        _boundNm.ServerManager.OnServerConnectionState += HandleServerConnectionState;
    }

    private void HandleClientConnectionState(ClientConnectionStateArgs args)
    {
        LocalConnectionState prev = _clientState;
        _clientState = args.ConnectionState;

        if (args.ConnectionState == LocalConnectionState.Started)
        {
            _userCancelledConnect = false;
            _showHostLeftPopup = false;
            bool isHost = _boundNm != null && _boundNm.ServerManager.Started;
            HandleBanner(isHost ? $"Listen Host started on port {_port}!" : $"Connected to {_address}:{_port}!", Color.green);
        }
        else if (args.ConnectionState == LocalConnectionState.Stopped)
        {
            if (_userCancelledConnect)
            {
                _userCancelledConnect = false;
            }
            else if (prev == LocalConnectionState.Starting)
            {
                string mode = _useBayouTcp ? "TCP/WS" : "UDP";
                HandleBanner($"Cannot reach {_address}:{_port} ({mode}). Check firewall/IP or switch UDP/TCP!", new Color(1f, 0.35f, 0.35f));
            }
            else if (prev == LocalConnectionState.Started)
            {
                if (allowListenHostButton && (_boundNm == null || !_boundNm.ServerManager.Started))
                {
                    _showHostLeftPopup = true;
                    HandleBanner("HOST LEFT — MATCH ENDED!", new Color(1f, 0.3f, 0.2f));
                }
                else
                {
                    HandleBanner("Disconnected from server", new Color(1f, 0.45f, 0.25f));
                }
            }
        }
    }

    private void HandleServerConnectionState(ServerConnectionStateArgs args)
    {
        _serverState = args.ConnectionState;
    }

    private async void BeginRelayHostAsync(NetworkManager nm)
    {
        if (_relayBusy) return;
        _relayBusy = true;
        _relayStatus = "Creating Relay Room...";
        _userCancelledConnect = false;
        _showHostLeftPopup = false;
        _activeJoinCode = "";

        string code = await RelayLink.StartHostViaRelayAsync(nm, 4);
        _relayBusy = false;

        if (!string.IsNullOrEmpty(code))
        {
            _activeJoinCode = code;
            _relayStatus = "";
            GUIUtility.systemCopyBuffer = code;
            HandleBanner($"RELAY HOST READY! Join Code: {code} (copied!)", Color.green);
        }
        else
        {
            _relayStatus = $"Relay Error: {RelayLink.LastError}";
            HandleBanner(_relayStatus, new Color(1f, 0.35f, 0.35f));
        }
    }

    private async void BeginRelayJoinAsync(NetworkManager nm, string code)
    {
        if (_relayBusy) return;
        _relayBusy = true;
        _relayStatus = $"Joining Relay ({code.Trim().ToUpperInvariant()})...";
        _userCancelledConnect = false;
        _showHostLeftPopup = false;

        bool ok = await RelayLink.JoinViaRelayAsync(nm, code);
        _relayBusy = false;

        if (ok)
        {
            _relayStatus = "";
            HandleBanner($"Connecting via Relay ({code.Trim().ToUpperInvariant()})...", Color.cyan);
        }
        else
        {
            _relayStatus = $"Relay Join Failed: {RelayLink.LastError}";
            HandleBanner(_relayStatus, new Color(1f, 0.35f, 0.35f));
        }
    }

    private void OnDestroy()
    {
        if (_boundNm != null)
        {
            if (_boundNm.ClientManager != null)
                _boundNm.ClientManager.OnClientConnectionState -= HandleClientConnectionState;
            if (_boundNm.ServerManager != null)
                _boundNm.ServerManager.OnServerConnectionState -= HandleServerConnectionState;
        }
        NetworkGameState.OnBannerFlash -= HandleBanner;
        NetworkSlimePlayer.OnLocalFeedback -= HandleBanner;
        NetworkSlimePlayer.MobileSwimInput = Vector2.zero;
    }

    private void HandleBanner(string msg, Color color)
    {
        _flashText = msg;
        _flashColor = color;
        _flashUntil = Time.unscaledTime + 3.0f;
    }

    private void Update()
    {
        UpdateVirtualJoystickInput();
    }

    private bool ShouldShowJoystick()
    {
        NetworkManager nm = InstanceFinder.NetworkManager;
        if (nm == null || !nm.ClientManager.Started) return false;
        if (NetworkSlimePlayer.Local == null || NetworkSlimePlayer.Local.OrbRoleValue == OrbRole.Spectator) return false;
        return Application.isMobilePlatform || Input.touchSupported || showTouchJoystickOnDesktop;
    }

    private void UpdateVirtualJoystickInput()
    {
        if (!ShouldShowJoystick())
        {
            _joystickTouchId = -1;
            _joystickKnobNormalized = Vector2.zero;
            NetworkSlimePlayer.MobileSwimInput = Vector2.zero;
            return;
        }

        // Convert GUI rect (top-left origin) to Screen coordinates (bottom-left origin)
        Vector2 centerScreen = new Vector2(
            _joystickScreenRect.center.x,
            Screen.height - _joystickScreenRect.center.y);
        float radius = _joystickScreenRect.width * 0.45f;

        if (Input.touchCount > 0)
        {
            bool found = false;
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch t = Input.GetTouch(i);
                if (t.phase == TouchPhase.Began && _joystickTouchId == -1)
                {
                    if (Vector2.Distance(t.position, centerScreen) <= radius * 1.4f)
                    {
                        _joystickTouchId = t.fingerId;
                    }
                }

                if (t.fingerId == _joystickTouchId)
                {
                    found = true;
                    if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                    {
                        _joystickTouchId = -1;
                        _joystickKnobNormalized = Vector2.zero;
                    }
                    else
                    {
                        Vector2 delta = t.position - centerScreen;
                        _joystickKnobNormalized = Vector2.ClampMagnitude(delta / Mathf.Max(1f, radius), 1f);
                    }
                }
            }

            if (!found)
            {
                _joystickTouchId = -1;
                _joystickKnobNormalized = Vector2.zero;
            }
        }
        else
        {
            _joystickTouchId = -1;
            _joystickKnobNormalized = Vector2.zero;
        }

        NetworkSlimePlayer.MobileSwimInput = _joystickKnobNormalized;
    }

    private void EnsureStyles(float uiScale)
    {
        int fontSize = Mathf.RoundToInt(14 * uiScale);
        if (_labelStyle != null && _labelStyle.fontSize == fontSize) return;

        _boxStyle = new GUIStyle(GUI.skin.box);
        _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = fontSize, wordWrap = true };
        _boldLabelStyle = new GUIStyle(GUI.skin.label) { fontSize = fontSize, fontStyle = FontStyle.Bold, wordWrap = true };
        _buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = fontSize, fontStyle = FontStyle.Bold };
        _textFieldStyle = new GUIStyle(GUI.skin.textField) { fontSize = fontSize };
        _scoreStyle = new GUIStyle(GUI.skin.box)
        {
            fontSize = Mathf.RoundToInt(20 * uiScale),
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        _bannerStyle = new GUIStyle(GUI.skin.box)
        {
            fontSize = Mathf.RoundToInt(22 * uiScale),
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            wordWrap = true
        };
    }

    private void OnGUI()
    {
        NetworkManager nm = InstanceFinder.NetworkManager;
        if (nm == null) return;

        // Safe-area aware scaling for iPhone notch / Android cutouts / high-DPI screens
        Rect safe = Screen.safeArea;
        float safeLeft = safe.xMin + 8f;
        float safeTop = (Screen.height - safe.yMax) + 8f;
        float safeWidth = safe.width - 16f;
        float safeHeight = safe.height - 16f;

        float uiScale = Mathf.Clamp(Screen.height / 720f, 0.85f, 1.85f);
        EnsureStyles(uiScale);

        TryBindNetworkManager();
        bool serverStarted = nm.ServerManager.Started;
        bool clientStarted = nm.ClientManager.Started;
        bool clientConnecting = !clientStarted && _clientState == LocalConnectionState.Starting;
        bool isDedicatedServer = serverStarted && !clientStarted;

        float leftPanelWidth = Mathf.Min(330f * uiScale, safeWidth * 0.42f);
        GUILayout.BeginArea(new Rect(safeLeft, safeTop, leftPanelWidth, safeHeight));
        GUILayout.BeginVertical(_boxStyle);

        string archLabel = allowListenHostButton ? "LISTEN SERVER" : "DEDICATED SERVER";
        string stateTag = (serverStarted && clientStarted) ? "[HOST]"
            : serverStarted ? "[SERVER]"
            : clientStarted ? "[CLIENT]"
            : clientConnecting ? "[CONNECTING...]"
            : "[OFFLINE]";
        GUILayout.Label($"JamInEye MP ({archLabel}) {stateTag}", _boldLabelStyle);

        if (_relayBusy)
        {
            GUILayout.Label(_relayStatus, _boldLabelStyle);
        }
        else if (clientConnecting && !serverStarted)
        {
            string modeLabel = !string.IsNullOrEmpty(_joinCodeInput) && allowListenHostButton
                ? "Unity Relay"
                : (_useBayouTcp ? "TCP/WS (Bayou)" : "UDP (Tugboat)");
            GUILayout.Label($"Connecting via {modeLabel}...", _boldLabelStyle);
            if (GUILayout.Button("Cancel Connection", _buttonStyle, GUILayout.Height(32f * uiScale)))
            {
                _userCancelledConnect = true;
                nm.ClientManager.StopConnection();
                HandleBanner("Connection cancelled.", Color.yellow);
            }
        }
        else if (!serverStarted && !clientStarted)
        {
            float btnH = 34f * uiScale;

            if (allowListenHostButton)
            {
                GUILayout.Label("Online (Unity Relay — Different Wi-Fi):", _boldLabelStyle);
                if (GUILayout.Button("Host via Relay (Get Join Code)", _buttonStyle, GUILayout.Height(btnH)))
                {
                    BeginRelayHostAsync(nm);
                }

                GUILayout.BeginHorizontal();
                GUILayout.Label("Code:", _labelStyle, GUILayout.Width(44f * uiScale));
                _joinCodeInput = GUILayout.TextField(_joinCodeInput, _textFieldStyle, GUILayout.Width(110f * uiScale));
                if (GUILayout.Button("Join Relay", _buttonStyle, GUILayout.Height(28f * uiScale)))
                {
                    BeginRelayJoinAsync(nm, _joinCodeInput);
                }
                GUILayout.EndHorizontal();

                if (!string.IsNullOrEmpty(_relayStatus))
                {
                    GUILayout.Label(_relayStatus, _labelStyle);
                }

                GUILayout.Space(6f);
                GUILayout.Label("Same Wi-Fi (Direct LAN IP):", _labelStyle);
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("IP:", _labelStyle, GUILayout.Width(28f * uiScale));
            _address = GUILayout.TextField(_address, _textFieldStyle, GUILayout.Width(140f * uiScale));
            string portStr = GUILayout.TextField(_port.ToString(), _textFieldStyle, GUILayout.Width(65f * uiScale));
            ushort.TryParse(portStr, out _port);
            GUILayout.EndHorizontal();

#if !UNITY_WEBGL || UNITY_EDITOR
            if (RelayLink.GetUnityTransport(nm) == null)
            {
                string protoBtn = _useBayouTcp ? "Transport: TCP/WS (Bayou)" : "Transport: UDP (Tugboat)";
                if (GUILayout.Button(protoBtn, _buttonStyle, GUILayout.Height(26f * uiScale)))
                {
                    _useBayouTcp = !_useBayouTcp;
                    PlayerPrefs.SetInt("JamInEye_UseBayouTcp", _useBayouTcp ? 1 : 0);
                    PlayerPrefs.Save();
                }
            }
#endif

            string joinLabel = allowListenHostButton ? "Join LAN IP (Same Wi-Fi)" : "Join Server (Start Client)";
            if (GUILayout.Button(joinLabel, _buttonStyle, GUILayout.Height(btnH)))
            {
                string trimmedIp = _address.Trim();
                _address = trimmedIp;
                PlayerPrefs.SetString("JamInEye_LastServerIP", trimmedIp);
                PlayerPrefs.Save();

                _userCancelledConnect = false;
                _showHostLeftPopup = false;
                _activeJoinCode = "";
                if (!RelayLink.ConfigureDirectLan(nm, trimmedIp, _port, asHost: false))
                {
                    DedicatedServerBootstrap.ConfigureMultipassClientTransport(nm, _useBayouTcp);
                    nm.TransportManager.Transport.SetClientAddress(trimmedIp);
                    nm.TransportManager.Transport.SetPort(_port);
                }
                nm.ClientManager.StartConnection();
                HandleBanner($"Connecting to {trimmedIp}:{_port}...", Color.cyan);
            }

#if !UNITY_WEBGL || UNITY_EDITOR
            if (allowListenHostButton)
            {
                if (GUILayout.Button("Start LAN Host (Same Wi-Fi)", _buttonStyle, GUILayout.Height(30f * uiScale)))
                {
                    _userCancelledConnect = false;
                    _showHostLeftPopup = false;
                    _activeJoinCode = "";
                    if (!RelayLink.ConfigureDirectLan(nm, "127.0.0.1", _port, asHost: true))
                    {
                        DedicatedServerBootstrap.ConfigureMultipassClientTransport(nm, _useBayouTcp);
                        nm.TransportManager.Transport.SetPort(_port);
                        nm.TransportManager.Transport.SetClientAddress("127.0.0.1");
                    }
                    nm.ServerManager.StartConnection();
                    nm.ClientManager.StartConnection();
                }
            }
            else
            {
                if (GUILayout.Button("Start Dedicated Server (No Player)", _buttonStyle, GUILayout.Height(btnH)))
                {
                    nm.TransportManager.Transport.SetPort(_port);
                    nm.ServerManager.StartConnection();
                }
            }
#endif
        }
        else
        {
            if (isDedicatedServer)
            {
                GUILayout.Label($"LAN IP: {DedicatedServerBootstrap.GetLocalIPv4()}:{_port}", _boldLabelStyle);
                GUILayout.Label($"Clients Connected: {nm.ServerManager.Clients.Count}", _labelStyle);
                if (GUILayout.Button("Stop Dedicated Server", _buttonStyle, GUILayout.Height(30f * uiScale)))
                {
                    nm.ServerManager.StopConnection(true);
                }
            }
            else if (serverStarted && clientStarted)
            {
                if (!string.IsNullOrEmpty(_activeJoinCode))
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"JOIN CODE: {_activeJoinCode}", _scoreStyle);
                    if (GUILayout.Button("Copy", _buttonStyle, GUILayout.Width(58f * uiScale), GUILayout.Height(32f * uiScale)))
                    {
                        GUIUtility.systemCopyBuffer = _activeJoinCode;
                        HandleBanner($"Copied Join Code: {_activeJoinCode}", Color.green);
                    }
                    GUILayout.EndHorizontal();
                }
                else
                {
                    GUILayout.Label($"Host LAN IP: {DedicatedServerBootstrap.GetLocalIPv4()}:{_port}", _boldLabelStyle);
                }

                GUILayout.Label($"Players Connected: {nm.ServerManager.Clients.Count}", _labelStyle);
                if (GUILayout.Button("Stop Host (Ends Match for Guest)", _buttonStyle, GUILayout.Height(30f * uiScale)))
                {
                    _userCancelledConnect = true;
                    _activeJoinCode = "";
                    nm.ClientManager.StopConnection();
                    nm.ServerManager.StopConnection(true);
                }
            }
            else if (clientStarted)
            {
                string hostInfo = !string.IsNullOrEmpty(_joinCodeInput) && allowListenHostButton
                    ? $"Relay Code: {_joinCodeInput.Trim().ToUpperInvariant()}"
                    : $"Host: {_address}:{_port}";
                GUILayout.Label($"{hostInfo} | Orbs: {NetworkSlimePlayer.All.Count}", _boldLabelStyle);
                if (GUILayout.Button("Disconnect", _buttonStyle, GUILayout.Height(30f * uiScale)))
                {
                    _userCancelledConnect = true;
                    nm.ClientManager.StopConnection();
                }
            }
        }

        // RTT + 150 ms Latency Test Controls
        long rtt = LatencyTestController.Instance != null
            ? LatencyTestController.Instance.GetCurrentRttMs()
            : (nm.TimeManager != null ? nm.TimeManager.RoundTripTime : 0);
        ushort tickRate = nm.TimeManager != null ? nm.TimeManager.TickRate : (ushort)0;
        string rttSuffix = (serverStarted && clientStarted) ? " (HOST)" : "";
        GUILayout.Label($"RTT: {rtt} ms{rttSuffix} | Tick: {tickRate} Hz", _boldLabelStyle);

        if (LatencyTestController.Instance != null)
        {
            bool simOn = LatencyTestController.Instance.IsSimulatedLatencyEnabled;
            string simLabel = simOn ? "150 ms Latency: ON [L]" : "150 ms Latency: OFF [L]";
            if (GUILayout.Button(simLabel, _buttonStyle, GUILayout.Height(28f * uiScale)))
            {
                LatencyTestController.Instance.ToggleSimulatedLatency();
            }
        }

        // Local Player Role, HP & Overcharge Bars
        NetworkSlimePlayer local = NetworkSlimePlayer.Local;
        if (local != null)
        {
            string roleDesc = local.OrbRoleValue == OrbRole.Shadow
                ? "SHADOW ORB — Safe in SHADOW | Bright kills"
                : local.OrbRoleValue == OrbRole.Light
                    ? "LIGHT ORB — Safe in SUNLIGHT | Dark kills"
                    : "SPECTATOR (Late Joiner View)";
            GUILayout.Label(roleDesc, _boldLabelStyle);

            if (local.OrbRoleValue != OrbRole.Spectator)
            {
                DrawMeter("HP", local.CurrentHP.Value, local.maxHP,
                    local.CurrentHP.Value < local.maxHP * 0.3f ? Color.red : Color.green, uiScale);
                DrawMeter("Overcharge", local.CurrentOvercharge.Value, local.maxOvercharge,
                    local.CurrentOvercharge.Value > local.maxOvercharge * 0.6f ? Color.red : new Color(0.75f, 0.25f, 1f), uiScale);

                GUILayout.Label($"Rejected Inputs (Server): {local.RejectedInputs.Value}", _labelStyle);

                if (GUILayout.Button(_showCheatsDrawer ? "Hide Cheat Tests" : "Show Cheat Tests (C/X/T/G)", _buttonStyle, GUILayout.Height(26f * uiScale)))
                {
                    _showCheatsDrawer = !_showCheatsDrawer;
                }

                if (_showCheatsDrawer)
                {
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("[C] Spam 20x", _buttonStyle)) local.TriggerCheatSpam();
                    if (GUILayout.Button("[X] 500x Launch", _buttonStyle)) local.TriggerCheatSpeedHack();
                    GUILayout.EndHorizontal();

                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("[T] TP Finish", _buttonStyle)) local.TriggerCheatTeleport();
                    if (GUILayout.Button("[G] Score=99", _buttonStyle)) local.TriggerCheatScoreAndGodMode();
                    GUILayout.EndHorizontal();
                }
            }
        }
        else if (isDedicatedServer)
        {
            // Show server-side rejected input counters for every connected player
            for (int i = 0; i < NetworkSlimePlayer.All.Count; i++)
            {
                NetworkSlimePlayer p = NetworkSlimePlayer.All[i];
                if (p == null) continue;
                GUILayout.Label($"{p.OrbRoleValue} (Client {p.OwnerId}) | HP:{p.CurrentHP.Value:F0} | Rejected:{p.RejectedInputs.Value}", _labelStyle);
            }
        }

        // Server Event Feed (also proves late-join replication)
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null && gs.Feed.Count > 0)
        {
            GUILayout.Space(4f);
            GUILayout.Label("Match Feed:", _boldLabelStyle);
            for (int i = 0; i < gs.Feed.Count; i++)
            {
                GUILayout.Label(gs.Feed[i], _labelStyle);
            }
        }

        GUILayout.EndVertical();
        GUILayout.EndArea();

        // Top-Center Scoreboard & Match Timer
        if (gs != null && (serverStarted || clientStarted))
        {
            float boardW = Mathf.Min(450f * uiScale, safeWidth * 0.58f);
            float boardH = 54f * uiScale;
            Rect boardRect = new Rect(safeLeft + (safeWidth - boardW) * 0.5f, safeTop, boardW, boardH);
            TimeSpan ts = TimeSpan.FromSeconds(Mathf.Max(0f, gs.MatchTimer.Value));
            string scoreText = NetworkFinishLine.Instance != null
                ? $"SHADOW {gs.ShadowProgress.Value:F0}% ({gs.ShadowScore.Value})  vs  ({gs.LightScore.Value}) {gs.LightProgress.Value:F0}% LIGHT  |  {ts:mm\\:ss}"
                : $"SHADOW  {gs.ShadowScore.Value}  :  {gs.LightScore.Value}  LIGHT   |   {ts:mm\\:ss}";
            GUI.Box(boardRect, scoreText, _scoreStyle);

            if (gs.Phase.Value == (int)MatchPhase.WaitingForPlayers && clientStarted)
            {
                float waitW = Mathf.Min(460f * uiScale, safeWidth * 0.7f);
                float waitH = 54f * uiScale;
                Rect waitRect = new Rect(safeLeft + (safeWidth - waitW) * 0.5f, safeTop + boardH + 12f, waitW, waitH);
                GUI.Box(waitRect, "WAITING FOR SECOND PLAYER...\nMatch starts when both Shadow & Light join", _bannerStyle);
            }
            else if (gs.Phase.Value == (int)MatchPhase.Finished && clientStarted)
            {
                Rect rematchRect = new Rect(safeLeft + (safeWidth - 180f * uiScale) * 0.5f, safeTop + boardH + 8f, 180f * uiScale, 36f * uiScale);
                if (GUI.Button(rematchRect, "Play Rematch", _buttonStyle))
                {
                    gs.ServerRequestRematch();
                }
            }
        }

        // Persistent HOST LEFT modal overlay on Guest when Listen Host closes the game
        if (_showHostLeftPopup && !serverStarted && !clientStarted)
        {
            float popW = Mathf.Min(500f * uiScale, safeWidth * 0.8f);
            float popH = 145f * uiScale;
            Rect popRect = new Rect(
                safeLeft + (safeWidth - popW) * 0.5f,
                safeTop + (safeHeight - popH) * 0.5f,
                popW,
                popH);

            Color oldContent = GUI.contentColor;
            GUI.contentColor = new Color(1f, 0.35f, 0.25f);
            GUI.Box(popRect,
                "HOST LEFT — MATCH ENDED!\n\nIn a Listen Server, the Host's PC is also the Server.\nClosing the Host terminates the match for all guests.",
                _bannerStyle);
            GUI.contentColor = oldContent;

            Rect okRect = new Rect(popRect.center.x - 60f * uiScale, popRect.yMax - 40f * uiScale, 120f * uiScale, 30f * uiScale);
            if (GUI.Button(okRect, "OK", _buttonStyle))
            {
                _showHostLeftPopup = false;
            }
        }

        // Flash Banner
        if (Time.unscaledTime < _flashUntil && !string.IsNullOrEmpty(_flashText))
        {
            float bannerW = Mathf.Min(540f * uiScale, safeWidth * 0.75f);
            float bannerH = 56f * uiScale;
            Rect bannerRect = new Rect(safeLeft + (safeWidth - bannerW) * 0.5f, safeTop + 70f * uiScale, bannerW, bannerH);
            Color oldColor = GUI.contentColor;
            GUI.contentColor = _flashColor;
            GUI.Box(bannerRect, _flashText, _bannerStyle);
            GUI.contentColor = oldColor;
        }

        // On-Screen Touch Virtual Joystick (bottom-left inside Safe Area for iOS & Android)
        if (ShouldShowJoystick())
        {
            float joySize = 130f * uiScale;
            _joystickScreenRect = new Rect(
                safeLeft + 14f,
                safeTop + safeHeight - joySize - 14f,
                joySize,
                joySize);

            GUI.Box(_joystickScreenRect, "SWIM", _boxStyle);
            float knobSize = 46f * uiScale;
            Vector2 center = _joystickScreenRect.center;
            Vector2 knobPos = center + new Vector2(_joystickKnobNormalized.x, -_joystickKnobNormalized.y) * (joySize * 0.34f);
            Rect knobRect = new Rect(knobPos.x - knobSize * 0.5f, knobPos.y - knobSize * 0.5f, knobSize, knobSize);
            Color prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.75f);
            GUI.DrawTexture(knobRect, _whiteTex);
            GUI.color = prev;
        }
    }

    private void DrawMeter(string label, float value, float max, Color fillColor, float uiScale)
    {
        GUILayout.Label($"{label}: {value:F0} / {max:F0}", _labelStyle);
        Rect r = GUILayoutUtility.GetRect(10f, 14f * uiScale, GUILayout.ExpandWidth(true));
        Color prev = GUI.color;
        GUI.color = new Color(0.15f, 0.15f, 0.18f, 0.9f);
        GUI.DrawTexture(r, _whiteTex);
        float pct = max > 0f ? Mathf.Clamp01(value / max) : 0f;
        GUI.color = fillColor;
        GUI.DrawTexture(new Rect(r.x, r.y, r.width * pct, r.height), _whiteTex);
        GUI.color = prev;
    }
}
