using System;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// Server-authoritative match state for JamInEye Asymmetric Multiplayer (Shadow Orb vs Light Orb).
/// All SyncVars and SyncLists automatically replicate to both active clients and late joiners.
/// </summary>
public class NetworkGameState : NetworkBehaviour
{
    public static NetworkGameState Instance { get; private set; }

    [Header("Match Rules (Server Authoritative)")]
    public int defaultWinningScore = 5;
    public float defaultMatchDuration = 180f;
    public int maxFeedEntries = 6;

    // Server-authoritative synchronized state (replicated to all & late joiners)
    public readonly SyncVar<int> ShadowScore = new SyncVar<int>(0);
    public readonly SyncVar<int> LightScore = new SyncVar<int>(0);
    public readonly SyncVar<int> WinningScore = new SyncVar<int>(5);
    public readonly SyncVar<int> Phase = new SyncVar<int>((int)MatchPhase.WaitingForPlayers);
    public readonly SyncVar<int> WinnerRole = new SyncVar<int>(-1);
    public readonly SyncVar<float> MatchTimer = new SyncVar<float>(180f);
    public readonly SyncVar<string> LastBanner = new SyncVar<string>("Waiting for Shadow & Light players...");
    public readonly SyncList<string> Feed = new SyncList<string>();

    // Local HUD flash hook
    public static event Action<string, Color> OnBannerFlash;
    public static event Action<Vector2> OnMutualAnnihilationFx;

    private double _lastRematchRequestTime = -10.0;
    private float _timerSyncAccumulator;

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        WinningScore.Value = defaultWinningScore;
        ShadowScore.Value = 0;
        LightScore.Value = 0;
        WinnerRole.Value = -1;
        MatchTimer.Value = defaultMatchDuration;
        Phase.Value = (int)MatchPhase.WaitingForPlayers;
        LastBanner.Value = "Waiting for Shadow & Light players...";
        Feed.Clear();
        ServerAddFeed("Dedicated Server ready. Waiting for players...");
    }

    public override void OnStartNetwork()
    {
        base.OnStartNetwork();
        if (TimeManager != null)
            TimeManager.OnTick += OnTick;
    }

    public override void OnStopNetwork()
    {
        if (TimeManager != null)
            TimeManager.OnTick -= OnTick;
        base.OnStopNetwork();
    }

    private void OnTick()
    {
        if (!IsServerInitialized) return;
        if (Phase.Value != (int)MatchPhase.Playing) return;

        _timerSyncAccumulator += (float)TimeManager.TickDelta;
        if (_timerSyncAccumulator >= 0.25f)
        {
            float next = Mathf.Max(0f, MatchTimer.Value - _timerSyncAccumulator);
            _timerSyncAccumulator = 0f;
            MatchTimer.Value = next;

            if (next <= 0f)
            {
                ServerFinishByTime();
            }
        }
    }

    public void ServerCheckMatchStart(bool hasShadow, bool hasLight)
    {
        if (!IsServerInitialized) return;

        if (Phase.Value == (int)MatchPhase.WaitingForPlayers && hasShadow && hasLight)
        {
            Phase.Value = (int)MatchPhase.Playing;
            MatchTimer.Value = defaultMatchDuration;
            ServerAddFeed("Both orbs connected! Match started!");
            ObserversRpcFlash("SHADOW vs LIGHT — BEGIN!", Color.cyan);
        }
        else if (Phase.Value == (int)MatchPhase.Playing && (!hasShadow || !hasLight))
        {
            LastBanner.Value = "Waiting for opponent to reconnect...";
            ServerAddFeed("A player disconnected.");
        }
    }

    public void ServerAwardPoint(OrbRole scorer, string reason)
    {
        if (!IsServerInitialized) return;
        if (Phase.Value == (int)MatchPhase.Finished) return;

        if (scorer == OrbRole.Shadow)
            ShadowScore.Value++;
        else if (scorer == OrbRole.Light)
            LightScore.Value++;
        else
            return;

        string msg = $"{reason} ({ShadowScore.Value} - {LightScore.Value})";
        ServerAddFeed(msg);
        Color flashColor = scorer == OrbRole.Shadow
            ? new Color(0.7f, 0.5f, 1f)
            : new Color(1f, 0.95f, 0.55f);
        ObserversRpcFlash(msg, flashColor);

        if (ShadowScore.Value >= WinningScore.Value)
        {
            ServerDeclareWinner(OrbRole.Shadow, "SHADOW ORB WINS!");
        }
        else if (LightScore.Value >= WinningScore.Value)
        {
            ServerDeclareWinner(OrbRole.Light, "LIGHT ORB WINS!");
        }
    }

    public void ServerRecordMutualKill(Vector2 contactWorldPos)
    {
        if (!IsServerInitialized) return;

        string msg = "ANNIHILATION! Shadow & Light touched — BOTH DESTROYED!";
        ServerAddFeed(msg);
        ObserversRpcMutualKill(contactWorldPos, msg);
    }

    public void ServerAddFeed(string entry)
    {
        if (!IsServerInitialized) return;
        string timestamped = $"[{TimeSpan.FromSeconds(Mathf.Max(0f, MatchTimer.Value)):mm\\:ss}] {entry}";
        Feed.Add(timestamped);
        while (Feed.Count > maxFeedEntries)
            Feed.RemoveAt(0);
        LastBanner.Value = entry;
        Debug.Log($"[Server Match] {entry}");
    }

    private void ServerFinishByTime()
    {
        if (ShadowScore.Value > LightScore.Value)
            ServerDeclareWinner(OrbRole.Shadow, "TIME UP — SHADOW ORB WINS!");
        else if (LightScore.Value > ShadowScore.Value)
            ServerDeclareWinner(OrbRole.Light, "TIME UP — LIGHT ORB WINS!");
        else
            ServerDeclareWinner(OrbRole.Spectator, "TIME UP — DRAW!");
    }

    private void ServerDeclareWinner(OrbRole winner, string banner)
    {
        WinnerRole.Value = (winner == OrbRole.Shadow || winner == OrbRole.Light) ? (int)winner : -1;
        Phase.Value = (int)MatchPhase.Finished;
        ServerAddFeed(banner);
        ObserversRpcFlash(banner, Color.yellow);
    }

    [ServerRpc(RequireOwnership = false)]
    public void ServerRequestRematch()
    {
        if (!IsServerInitialized) return;
        double now = TimeManager.TicksToTime(TimeManager.Tick);
        if (now - _lastRematchRequestTime < 1.0) return;
        _lastRematchRequestTime = now;

        ShadowScore.Value = 0;
        LightScore.Value = 0;
        WinnerRole.Value = -1;
        MatchTimer.Value = defaultMatchDuration;
        Phase.Value = (int)MatchPhase.Playing;
        Feed.Clear();
        ServerAddFeed("Rematch started by server!");
        ObserversRpcFlash("REMATCH — SHADOW vs LIGHT!", Color.cyan);

        if (NetworkEclipseGoal.Instance != null)
            NetworkEclipseGoal.Instance.ServerRespawnAtNextPoint();
    }

    [ObserversRpc]
    private void ObserversRpcFlash(string message, Color color)
    {
        OnBannerFlash?.Invoke(message, color);
    }

    [ObserversRpc]
    private void ObserversRpcMutualKill(Vector2 worldPos, string message)
    {
        OnMutualAnnihilationFx?.Invoke(worldPos);
        OnBannerFlash?.Invoke(message, Color.magenta);
    }
}
