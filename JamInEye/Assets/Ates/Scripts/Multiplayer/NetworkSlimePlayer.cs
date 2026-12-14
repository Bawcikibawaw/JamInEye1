using System.Collections.Generic;
using FishNet.Connection;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Server-authoritative multiplayer soft-body player for JamInEye (Shadow Orb vs Light Orb).
/// - Shadow Orb (Player 1): heals & swims in Shadows, overcharges in Shadows, burns in Sunlight, dies to BrightObs, bounces off DarkObs.
/// - Light Orb (Player 2): heals & swims in Sunlight, overcharges in Sunlight, burns in Shadows, dies to DarkObs, bounces off BrightObs.
/// - Mutual Kill: when Shadow and Light touch on the server, both annihilate simultaneously.
/// - Client Authoritative is OFF: clients send only validated/rate-limited inputs; the server decides movement, HP, hits, kills, and score.
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(CircleCollider2D))]
public class NetworkSlimePlayer : NetworkBehaviour
{
    public static readonly List<NetworkSlimePlayer> All = new List<NetworkSlimePlayer>();
    public static NetworkSlimePlayer Local;

    // Cross-platform hook filled by VirtualJoystick on Android/iOS (and optional on PC)
    public static Vector2 MobileSwimInput;
    public static event System.Action<string, Color> OnLocalFeedback;

    private static void EmitLocalFeedback(string message, Color color)
    {
        Debug.Log($"[Player Feedback] {message}");
        OnLocalFeedback?.Invoke(message, color);
    }

    [Header("Spawn Positions")]
    public Vector2 shadowSpawnPos = new Vector2(-7.5f, 0f);
    public Vector2 lightSpawnPos = new Vector2(7.5f, 0f);
    public Vector2 arenaBounds = new Vector2(11.2f, 6.2f);

    [Header("Movement & Slingshot (Server Authoritative)")]
    public float launchForce = 7.5f;
    public float maxDragDistance = 3.5f;
    public float airDrag = 2.0f;
    public float stopThreshold = 1.6f;
    public float swimSpeed = 6.0f;
    public float jumpPowerCost = 5f;
    public float playerTouchKillRadius = 1.05f;

    [Header("Asymmetric Energy Rules (Server Authoritative)")]
    public float maxHP = 70f;
    public float maxOvercharge = 15f;
    public float safeRegenRate = 24f;
    public float overchargeRate = 4.5f;
    public float dangerBurnBase = 6.5f;
    public float burnMultiplierIncrease = 0.8f;
    public float respawnDelay = 2.0f;

    [Header("Visual References")]
    public SpriteRenderer bodyRenderer;
    public SpriteRenderer eyeRenderer;
    public SpriteRenderer auraRenderer;
    public LineRenderer trajectoryLine;
    public Transform[] visualEdgeBones;
    public int trajectoryPoints = 18;
    public float trajectoryTimeStep = 0.045f;

    // Server-authoritative synchronized state
    public readonly SyncVar<byte> Role = new SyncVar<byte>((byte)OrbRole.Spectator);
    public readonly SyncVar<float> CurrentHP = new SyncVar<float>(70f);
    public readonly SyncVar<float> CurrentOvercharge = new SyncVar<float>(0f);
    public readonly SyncVar<bool> IsDead = new SyncVar<bool>(false);
    public readonly SyncVar<bool> InSafeZone = new SyncVar<bool>(true);
    public readonly SyncVar<bool> IsFlying = new SyncVar<bool>(false);
    public readonly SyncVar<int> RejectedInputs = new SyncVar<int>(0);

    // Server-only rate-limit & simulation memory
    private const double MinInputGap = 0.030;  // 30 ms rate limit on tick swim input
    private const double MinLaunchGap = 0.300; // 300 ms cooldown on slingshot launch
    private double _lastSwimInputTime = -1.0;
    private double _lastLaunchTime = -1.0;
    private Vector2 _serverSwimInput;
    private float _serverBurnMultiplier = 1f;
    private float _serverRespawnTimer;
    private float _serverGraceTimer;

    // Client-side aiming & soft-body visuals
    private Rigidbody2D _rb;
    private CircleCollider2D _collider;
    private Vector3[] _boneHomeLocal;
    private bool _isDragging;
    private int _activeTouchId = -1;
    private Vector2 _dragStartScreen;
    private Vector2 _currentDragDelta;
    private float _currentAlpha = 1f;
    private bool _sentDebugRpcThisTick;

    public OrbRole OrbRoleValue => (OrbRole)Role.Value;
    public bool IsDragging => _isDragging;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _collider = GetComponent<CircleCollider2D>();

        _rb.gravityScale = 0f;
        _rb.freezeRotation = true;
        _rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        _rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        CacheVisualBones();

        Role.OnChange += OnRoleChanged;
        IsDead.OnChange += OnDeadChanged;
    }

    private void OnDestroy()
    {
        Role.OnChange -= OnRoleChanged;
        IsDead.OnChange -= OnDeadChanged;
        All.Remove(this);
        if (Local == this) Local = null;
    }

    private void CacheVisualBones()
    {
        if (visualEdgeBones == null || visualEdgeBones.Length == 0) return;
        _boneHomeLocal = new Vector3[visualEdgeBones.Length];
        for (int i = 0; i < visualEdgeBones.Length; i++)
        {
            if (visualEdgeBones[i] != null)
                _boneHomeLocal[i] = visualEdgeBones[i].localPosition;
        }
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

    public override void OnStartServer()
    {
        base.OnStartServer();
        if (!All.Contains(this))
            All.Add(this);

        bool shadowTaken = false;
        bool lightTaken = false;
        foreach (NetworkSlimePlayer p in All)
        {
            if (p == this) continue;
            if (p.OrbRoleValue == OrbRole.Shadow) shadowTaken = true;
            else if (p.OrbRoleValue == OrbRole.Light) lightTaken = true;
        }

        if (!shadowTaken)
            Role.Value = (byte)OrbRole.Shadow;
        else if (!lightTaken)
            Role.Value = (byte)OrbRole.Light;
        else
            Role.Value = (byte)OrbRole.Spectator;

        ServerRespawnNow();
        ApplyRoleVisuals();

        if (NetworkGameState.Instance != null)
        {
            NetworkGameState.Instance.ServerAddFeed($"Client {OwnerId} joined as {OrbRoleValue} Orb.");
            NotifyMatchRoster();
        }
    }

    public override void OnStopServer()
    {
        All.Remove(this);
        NotifyMatchRoster();
        base.OnStopServer();
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        if (!All.Contains(this))
            All.Add(this);

        if (IsOwner)
            Local = this;

        // Clients never simulate authoritative physics; NetworkTransform replicates server position
        if (!IsServerInitialized)
        {
            _rb.bodyType = RigidbodyType2D.Kinematic;
            _rb.linearVelocity = Vector2.zero;
        }

        ApplyRoleVisuals();
    }

    public override void OnStopClient()
    {
        All.Remove(this);
        if (Local == this) Local = null;
        base.OnStopClient();
    }

    private void NotifyMatchRoster()
    {
        if (!IsServerInitialized || NetworkGameState.Instance == null) return;
        bool hasShadow = false;
        bool hasLight = false;
        foreach (NetworkSlimePlayer p in All)
        {
            if (p == null) continue;
            if (p.OrbRoleValue == OrbRole.Shadow) hasShadow = true;
            else if (p.OrbRoleValue == OrbRole.Light) hasLight = true;
        }
        NetworkGameState.Instance.ServerCheckMatchStart(hasShadow, hasLight);
    }

    private void OnRoleChanged(byte prev, byte next, bool asServer)
    {
        ApplyRoleVisuals();
    }

    private void OnDeadChanged(bool prev, bool next, bool asServer)
    {
        if (next && IsOwner)
            CancelLocalAim();
        ApplyRoleVisuals();
    }

    private bool IsMatchPlaying()
    {
        return NetworkGameState.Instance != null &&
               NetworkGameState.Instance.Phase.Value == (int)MatchPhase.Playing;
    }

    private void Update()
    {
        UpdateVisualSoftBodyAndAlpha();

        if (!IsOwner || OrbRoleValue == OrbRole.Spectator) return;

        if (!IsDead.Value && IsMatchPlaying())
        {
            HandleCrossPlatformAimInput();
        }
        else if (_isDragging)
        {
            CancelLocalAim();
        }

        // Keyboard cheat test keys for PC (mobile players use the HUD Cheat Drawer buttons)
        HandleDebugCheatKeys();
    }

    private void OnTick()
    {
        // 1. Owner sends swimming input to server on every tick
        if (IsOwner && OrbRoleValue != OrbRole.Spectator)
        {
            if (_sentDebugRpcThisTick)
            {
                _sentDebugRpcThisTick = false;
            }
            else if (!IsDead.Value && !_isDragging)
            {
                Vector2 swim = ReadOwnerSwimInput();
                ServerSetSwimInput(swim);
            }
            else
            {
                ServerSetSwimInput(Vector2.zero);
            }
        }

        // 2. Server runs all authoritative physics, asymmetric Shadow/Light rules, pickups, and mutual kills
        if (IsServerInitialized)
        {
            ServerSimulateTick((float)TimeManager.TickDelta);
        }
    }

    private Vector2 ReadOwnerSwimInput()
    {
        if (MobileSwimInput.sqrMagnitude > 0.01f)
            return Vector2.ClampMagnitude(MobileSwimInput, 1f);

        float h = Input.GetAxisRaw("Horizontal");
        float v = Input.GetAxisRaw("Vertical");
        Vector2 kb = new Vector2(h, v);
        return kb.sqrMagnitude > 1f ? kb.normalized : kb;
    }

    private void HandleCrossPlatformAimInput()
    {
        // Touch input (Android & iOS)
        if (Input.touchCount > 0)
        {
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch t = Input.GetTouch(i);
                if (t.phase == TouchPhase.Began && _activeTouchId == -1)
                {
                    if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(t.fingerId))
                        continue;
                    // Reserve bottom-left quadrant for virtual joystick on touch screens
                    if (t.position.x < Screen.width * 0.32f && t.position.y < Screen.height * 0.42f)
                        continue;

                    _activeTouchId = t.fingerId;
                    BeginAim(t.position);
                }
                else if (t.fingerId == _activeTouchId)
                {
                    if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                    {
                        UpdateAim(t.position);
                    }
                    else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
                    {
                        ReleaseAim(t.position);
                        _activeTouchId = -1;
                    }
                }
            }
            return;
        }

        // Mouse input (Windows / macOS / Editor)
        if (Input.GetMouseButtonDown(0))
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return;
            BeginAim(Input.mousePosition);
        }
        else if (Input.GetMouseButton(0) && _isDragging)
        {
            UpdateAim(Input.mousePosition);
        }
        else if (Input.GetMouseButtonUp(0) && _isDragging)
        {
            ReleaseAim(Input.mousePosition);
        }
    }

    public void BeginAim(Vector2 screenPos)
    {
        if (IsFlying.Value && !InSafeZone.Value) return;

        _isDragging = true;
        _dragStartScreen = screenPos;
        _currentDragDelta = Vector2.zero;

        if (trajectoryLine != null)
            trajectoryLine.enabled = true;
    }

    public void UpdateAim(Vector2 screenPos)
    {
        if (!_isDragging) return;
        _currentDragDelta = ScreenDeltaToWorldDelta(_dragStartScreen, screenPos);
        DrawTrajectory(-_currentDragDelta * launchForce);
    }

    public void ReleaseAim(Vector2 screenPos)
    {
        if (!_isDragging) return;
        Vector2 delta = ScreenDeltaToWorldDelta(_dragStartScreen, screenPos);
        CancelLocalAim();

        if (delta.sqrMagnitude >= 0.04f)
        {
            ServerRequestLaunch(delta);
        }
    }

    private void CancelLocalAim()
    {
        _isDragging = false;
        _currentDragDelta = Vector2.zero;
        if (trajectoryLine != null)
            trajectoryLine.enabled = false;
    }

    private Vector2 ScreenDeltaToWorldDelta(Vector2 startScreen, Vector2 currentScreen)
    {
        Camera cam = Camera.main;
        if (cam == null) return Vector2.zero;

        Vector2 screenDelta = currentScreen - startScreen;
        float zDist = Mathf.Abs(cam.transform.position.z - transform.position.z);
        Vector3 a = cam.ScreenToWorldPoint(new Vector3(0f, 0f, zDist));
        Vector3 b = cam.ScreenToWorldPoint(new Vector3(screenDelta.x, screenDelta.y, zDist));
        return Vector2.ClampMagnitude((Vector2)(b - a), maxDragDistance);
    }

    private void DrawTrajectory(Vector2 initialVelocity)
    {
        if (trajectoryLine == null) return;
        trajectoryLine.positionCount = trajectoryPoints;
        Vector2 p = transform.position;
        Vector2 v = initialVelocity;
        float dragDecay = Mathf.Exp(-airDrag * trajectoryTimeStep);
        for (int i = 0; i < trajectoryPoints; i++)
        {
            trajectoryLine.SetPosition(i, new Vector3(p.x, p.y, -0.1f));
            p += v * trajectoryTimeStep;
            v *= dragDecay;
        }
    }

    // -------------------------------------------------------------------------
    // SERVER-AUTHORITATIVE RPCs (Input-Up, Validated & Rate-Limited)
    // -------------------------------------------------------------------------

    [ServerRpc]
    public void ServerSetSwimInput(Vector2 dir)
    {
        if (float.IsNaN(dir.x) || float.IsNaN(dir.y) || float.IsInfinity(dir.x) || float.IsInfinity(dir.y))
            return;

        dir = Vector2.ClampMagnitude(dir, 1f);

        if (OrbRoleValue == OrbRole.Spectator || IsDead.Value)
            return;

        double now = TimeManager.TicksToTime(TimeManager.Tick);
        if (_lastSwimInputTime >= 0 && now - _lastSwimInputTime < MinInputGap)
        {
            RejectedInputs.Value++;
            Debug.Log($"[Server] Rejected input from client {OwnerId}: too fast.");
            return;
        }
        _lastSwimInputTime = now;
        _serverSwimInput = IsMatchPlaying() ? dir : Vector2.zero;
    }

    [ServerRpc]
    public void ServerRequestLaunch(Vector2 dragDelta)
    {
        if (float.IsNaN(dragDelta.x) || float.IsNaN(dragDelta.y) ||
            float.IsInfinity(dragDelta.x) || float.IsInfinity(dragDelta.y))
            return;

        if (OrbRoleValue == OrbRole.Spectator || IsDead.Value)
            return;

        if (!IsMatchPlaying())
        {
            TargetRefused(Owner, "WAITING FOR PLAYER 2");
            return;
        }

        double now = TimeManager.TicksToTime(TimeManager.Tick);
        if (_lastLaunchTime >= 0 && now - _lastLaunchTime < MinLaunchGap)
        {
            RejectedInputs.Value++;
            Debug.Log($"[Server] Rejected launch from client {OwnerId}: too fast.");
            TargetRefused(Owner, "TOO FAST");
            return;
        }

        // Prevent mid-air launch exploit outside safe zone
        if (IsFlying.Value && !InSafeZone.Value)
        {
            RejectedInputs.Value++;
            Debug.Log($"[Server] Rejected mid-air launch from client {OwnerId}.");
            TargetRefused(Owner, "MUST LAND FIRST");
            return;
        }

        // Anti-speed-hack clamp on server
        if (dragDelta.magnitude > maxDragDistance * 1.05f)
        {
            Debug.Log($"[Server] Clamped oversized launch ({dragDelta.magnitude:F1}) from client {OwnerId} to {maxDragDistance}.");
        }
        dragDelta = Vector2.ClampMagnitude(dragDelta, maxDragDistance);

        // Energy cost check on server
        float totalCharge = CurrentHP.Value + CurrentOvercharge.Value;
        if (totalCharge < jumpPowerCost)
        {
            TargetRefused(Owner, "LOW ENERGY");
            return;
        }

        _lastLaunchTime = now;

        float cost = jumpPowerCost;
        float ocDrain = Mathf.Min(CurrentOvercharge.Value, cost);
        CurrentOvercharge.Value -= ocDrain;
        cost -= ocDrain;
        CurrentHP.Value = Mathf.Max(0f, CurrentHP.Value - cost);

        Vector2 launchVel = -dragDelta * launchForce;
        _rb.linearVelocity = launchVel;
        IsFlying.Value = true;
        _serverGraceTimer = 0.25f;
        ObserversRpcPlaySfx("RelaseSFX");
    }

    [TargetRpc]
    private void TargetRefused(NetworkConnection target, string reason)
    {
        EmitLocalFeedback($"SERVER REFUSED: {reason}", Color.red);
    }

    [ObserversRpc]
    private void ObserversRpcPlaySfx(string soundName)
    {
        if (MainAudioManager.Instance != null)
            MainAudioManager.Instance.Play(soundName);
    }

    // -------------------------------------------------------------------------
    // SERVER SIMULATION TICK (Physics + Asymmetric Rules + Mutual Kill)
    // -------------------------------------------------------------------------

    private void ServerSimulateTick(float dt)
    {
        if (OrbRoleValue == OrbRole.Spectator) return;

        // Hold match frozen until BOTH Shadow and Light players have joined
        if (!IsMatchPlaying())
        {
            _rb.linearVelocity = Vector2.zero;
            _serverSwimInput = Vector2.zero;
            IsFlying.Value = false;
            if (NetworkGameState.Instance != null &&
                NetworkGameState.Instance.Phase.Value == (int)MatchPhase.WaitingForPlayers)
            {
                CurrentHP.Value = maxHP;
                CurrentOvercharge.Value = 0f;
                _serverBurnMultiplier = 1f;
            }
            return;
        }

        if (IsDead.Value)
        {
            _rb.linearVelocity = Vector2.zero;
            _serverRespawnTimer -= dt;
            if (_serverRespawnTimer <= 0f)
                ServerRespawnNow();
            return;
        }

        if (_serverGraceTimer > 0f)
            _serverGraceTimer -= dt;

        // Determine Shadow vs Sunlight at server position
        Vector2 pos = _rb.position;
        bool inShadow = NetworkShadowArea.IsPointInShadow(pos);
        bool isShadowOrb = OrbRoleValue == OrbRole.Shadow;

        // EXACT OPPOSITE SAFE ZONES:
        // Shadow Orb is safe in Shadow; Light Orb is safe in Sunlight!
        bool safe = isShadowOrb ? inShadow : !inShadow;
        InSafeZone.Value = safe;

        // Movement: flying air drag vs safe-zone swimming
        if (IsFlying.Value)
        {
            _rb.linearVelocity *= Mathf.Exp(-airDrag * dt);
            if (_rb.linearVelocity.magnitude <= stopThreshold)
            {
                IsFlying.Value = false;
                if (!safe) _rb.linearVelocity *= 0.5f;
            }
        }
        else if (safe)
        {
            Vector2 targetVel = _serverSwimInput * swimSpeed;
            _rb.linearVelocity = Vector2.Lerp(_rb.linearVelocity, targetVel, 1f - Mathf.Exp(-12f * dt));
        }
        else
        {
            // Outside safe zone and not flying: slow friction stop (must slingshot!)
            _rb.linearVelocity *= Mathf.Exp(-6f * dt);
        }

        // Keep inside arena bounds only in simple box arena (real levels use Tilemap Wall colliders)
        if (NetworkFinishLine.Instance == null)
        {
            Vector2 clampedPos = new Vector2(
                Mathf.Clamp(_rb.position.x, -arenaBounds.x, arenaBounds.x),
                Mathf.Clamp(_rb.position.y, -arenaBounds.y, arenaBounds.y));
            if ((clampedPos - _rb.position).sqrMagnitude > 0.0001f)
            {
                _rb.position = clampedPos;
                Vector2 v = _rb.linearVelocity;
                if (Mathf.Abs(clampedPos.x) >= arenaBounds.x - 0.01f) v.x = -v.x * 0.65f;
                if (Mathf.Abs(clampedPos.y) >= arenaBounds.y - 0.01f) v.y = -v.y * 0.65f;
                _rb.linearVelocity = v;
            }
        }

        bool isRaceMode = NetworkFinishLine.Instance != null;

        // Real level BrightObs (layer 10) & DarkObs (layer 11) asymmetric server check
        if (ServerCheckLevelObstacles(isShadowOrb, isRaceMode))
            return;

        // Energy: Safe Zone (Regen -> Overcharge) vs Danger Zone (Burn)
        bool matchActive = NetworkGameState.Instance == null ||
                           NetworkGameState.Instance.Phase.Value != (int)MatchPhase.Finished;

        if (matchActive)
        {
            if (safe)
            {
                if (CurrentHP.Value < maxHP)
                {
                    CurrentHP.Value = Mathf.Min(maxHP, CurrentHP.Value + safeRegenRate * dt);
                }
                else
                {
                    CurrentOvercharge.Value = Mathf.Min(maxOvercharge, CurrentOvercharge.Value + overchargeRate * dt);
                    _serverBurnMultiplier += burnMultiplierIncrease * dt;
                }
            }
            else
            {
                float burn = dangerBurnBase * _serverBurnMultiplier * dt;
                if (CurrentOvercharge.Value > 0f)
                {
                    float ocDrain = Mathf.Min(CurrentOvercharge.Value, burn);
                    CurrentOvercharge.Value -= ocDrain;
                    burn -= ocDrain;
                }
                CurrentHP.Value = Mathf.Max(0f, CurrentHP.Value - burn);
                _serverBurnMultiplier = Mathf.Max(1f, _serverBurnMultiplier - dt);
            }

            // Overcharge or Burn death checks
            if (CurrentOvercharge.Value >= maxOvercharge)
            {
                string msg = isShadowOrb
                    ? "Shadow Orb overcharged in darkness — back to start!"
                    : "Light Orb overexposed in sunlight — back to start!";
                ServerDie(msg, awardOpponentPoint: !isRaceMode);
                return;
            }
            if (CurrentHP.Value <= 0f && CurrentOvercharge.Value <= 0f)
            {
                string msg = isShadowOrb
                    ? "Shadow Orb burned in sunlight — back to start!"
                    : "Light Orb extinguished in shadow — back to start!";
                ServerDie(msg, awardOpponentPoint: !isRaceMode);
                return;
            }

            // Server-authoritative Eclipse Goal pickup check
            if (NetworkEclipseGoal.Instance != null)
            {
                Vector2 goalPos = NetworkEclipseGoal.Instance.CurrentSpawnPosition.Value;
                if (Vector2.Distance(_rb.position, goalPos) <= NetworkEclipseGoal.Instance.pickupRadius)
                {
                    string scorerName = isShadowOrb ? "Shadow Orb" : "Light Orb";
                    NetworkEclipseGoal.Instance.ServerRespawnAtNextPoint();
                    NetworkGameState.Instance?.ServerAwardPoint(OrbRoleValue, $"{scorerName} captured the Eclipse Orb!");
                    ObserversRpcPlaySfx("LevelChangeSFX");
                }
            }

            // Server-authoritative MUTUAL KILL check (Shadow & Light touch each other)
            if (isShadowOrb)
            {
                ServerCheckMutualPlayerCollision();
            }
        }
    }

    private bool ServerCheckLevelObstacles(bool isShadowOrb, bool isRaceMode)
    {
        int lethalMask = isShadowOrb ? LayerMask.GetMask("BrightObs") : LayerMask.GetMask("DarkObs");
        if (lethalMask == 0) return false;

        Collider2D hit = Physics2D.OverlapCircle(_rb.position, 0.56f, lethalMask);
        if (hit == null) return false;

        string msg = isShadowOrb
            ? "Shadow Orb hit Bright Obstacle — back to start!"
            : "Light Orb hit Dark Obstacle — back to start!";
        ObserversRpcPlaySfx(isShadowOrb ? "BrightHit" : "DarkHit");
        ServerDie(msg, awardOpponentPoint: !isRaceMode);
        return true;
    }

    private void ServerCheckMutualPlayerCollision()
    {
        for (int i = 0; i < All.Count; i++)
        {
            NetworkSlimePlayer other = All[i];
            if (other == null || other == this) continue;
            if (other.OrbRoleValue != OrbRole.Light || other.IsDead.Value) continue;

            float dist = Vector2.Distance(_rb.position, other._rb.position);
            if (dist <= playerTouchKillRadius)
            {
                Vector2 midpoint = (_rb.position + other._rb.position) * 0.5f;
                NetworkGameState.Instance?.ServerRecordMutualKill(midpoint);

                // Both die simultaneously on contact!
                ServerDie("ANNIHILATION!", awardOpponentPoint: false);
                other.ServerDie("ANNIHILATION!", awardOpponentPoint: false);
                return;
            }
        }
    }

    /// <summary>
    /// Called by NetworkPatrolHazard or triggers on the server.
    /// Shadow Orb dies to Bright hazards and bounces off Dark hazards.
    /// Light Orb dies to Dark hazards and bounces off Bright hazards.
    /// </summary>
    public void ServerHandleHazardContact(bool isBrightHazard, Vector2 hazardPosition)
    {
        if (!IsServerInitialized || IsDead.Value || OrbRoleValue == OrbRole.Spectator)
            return;

        bool isShadowOrb = OrbRoleValue == OrbRole.Shadow;
        bool isLethal = (isShadowOrb && isBrightHazard) || (!isShadowOrb && !isBrightHazard);

        if (isLethal)
        {
            bool isRaceMode = NetworkFinishLine.Instance != null;
            string msg = isShadowOrb
                ? (isRaceMode ? "Shadow Orb hit by Bright Patrol — back to start!" : "Shadow Orb hit by Bright Creature! +1 Light")
                : (isRaceMode ? "Light Orb hit by Dark Patrol — back to start!" : "Light Orb hit by Dark Creature! +1 Shadow");
            ObserversRpcPlaySfx(isBrightHazard ? "BrightHit" : "DarkHit");
            ServerDie(msg, awardOpponentPoint: !isRaceMode);
        }
        else
        {
            // Non-lethal opposite-safe bounce!
            Vector2 pushDir = (_rb.position - hazardPosition).normalized;
            if (pushDir.sqrMagnitude < 0.01f) pushDir = Vector2.up;
            float bounceSpeed = Mathf.Max(_rb.linearVelocity.magnitude, 6f);
            _rb.linearVelocity = pushDir * bounceSpeed;
            IsFlying.Value = true;
            ObserversRpcPlaySfx(isBrightHazard ? "BrightHit" : "DarkHit");
        }
    }

    public void ServerDie(string reason, bool awardOpponentPoint)
    {
        if (!IsServerInitialized || IsDead.Value) return;

        IsDead.Value = true;
        IsFlying.Value = false;
        _rb.linearVelocity = Vector2.zero;
        _serverSwimInput = Vector2.zero;
        _serverRespawnTimer = respawnDelay;

        ObserversRpcPlaySfx("PlayerDeadSFX");

        if (awardOpponentPoint && NetworkGameState.Instance != null)
        {
            OrbRole opponent = OrbRoleValue == OrbRole.Shadow ? OrbRole.Light : OrbRole.Shadow;
            NetworkGameState.Instance.ServerAwardPoint(opponent, reason);
        }
        else if (NetworkGameState.Instance != null && !string.IsNullOrEmpty(reason) && reason != "ANNIHILATION!")
        {
            NetworkGameState.Instance.ServerAddFeed(reason);
        }
    }

    public void ServerRespawnNow()
    {
        if (!IsServerInitialized) return;

        IsDead.Value = false;
        IsFlying.Value = false;
        CurrentHP.Value = maxHP;
        CurrentOvercharge.Value = 0f;
        _serverBurnMultiplier = 1f;
        _serverSwimInput = Vector2.zero;
        _rb.linearVelocity = Vector2.zero;

        Vector2 sSpawn = NetworkFinishLine.Instance != null ? NetworkFinishLine.Instance.shadowSpawnPosition : shadowSpawnPos;
        Vector2 lSpawn = NetworkFinishLine.Instance != null ? NetworkFinishLine.Instance.lightSpawnPosition : lightSpawnPos;

        if (OrbRoleValue == OrbRole.Shadow)
        {
            _rb.position = sSpawn;
            transform.position = new Vector3(sSpawn.x, sSpawn.y, 0f);
            InSafeZone.Value = true;
        }
        else if (OrbRoleValue == OrbRole.Light)
        {
            _rb.position = lSpawn;
            transform.position = new Vector3(lSpawn.x, lSpawn.y, 0f);
            InSafeZone.Value = true;
        }
        else
        {
            _rb.position = sSpawn + new Vector2(0f, 100f);
            transform.position = new Vector3(sSpawn.x, sSpawn.y + 100f, 0f);
        }
    }

    // -------------------------------------------------------------------------
    // ANTI-CHEAT DEMO TRIGGERS (callable from Keyboard OR Mobile HUD Drawer)
    // -------------------------------------------------------------------------

    private void HandleDebugCheatKeys()
    {
        if (Input.GetKeyDown(KeyCode.C)) TriggerCheatSpam();
        if (Input.GetKeyDown(KeyCode.X)) TriggerCheatSpeedHack();
        if (Input.GetKeyDown(KeyCode.T)) TriggerCheatTeleport();
        if (Input.GetKeyDown(KeyCode.G)) TriggerCheatScoreAndGodMode();
    }

    public void TriggerCheatSpam()
    {
        if (!IsOwner) return;
        _sentDebugRpcThisTick = true;
        for (int i = 0; i < 20; i++)
            ServerSetSwimInput(Vector2.right);
        EmitLocalFeedback("CHEAT [C]: Spammed 20 inputs (check Rejected counter!)", Color.yellow);
    }

    public void TriggerCheatSpeedHack()
    {
        if (!IsOwner) return;
        ServerRequestLaunch(new Vector2(-500f, 0f));
        EmitLocalFeedback("CHEAT [X]: Sent 500x launch (clamped by server!)", Color.yellow);
    }

    public void TriggerCheatTeleport()
    {
        if (!IsOwner) return;
        Vector3 target = NetworkFinishLine.Instance != null
            ? NetworkFinishLine.Instance.transform.position
            : (NetworkEclipseGoal.Instance != null ? NetworkEclipseGoal.Instance.transform.position : Vector3.zero);

        if (IsServerInitialized)
        {
            // Listen Host IS the server — direct position/Rigidbody write is authoritative!
            transform.position = target;
            _rb.position = target;
            _rb.linearVelocity = Vector2.zero;
            EmitLocalFeedback("HOST AUTHORITY [T]: Teleported to Finish (Host IS the server!)", Color.magenta);
        }
        else
        {
            // Guest/Client-only — local direct write with no RPC snaps back within 1 tick!
            transform.position = target;
            EmitLocalFeedback("GUEST CHEAT [T] REFUSED: Local teleport snapped back by server!", Color.yellow);
        }
    }

    public void TriggerCheatScoreAndGodMode()
    {
        if (!IsOwner) return;

        if (IsServerInitialized)
        {
            // Listen Host IS the server — SyncVar writes propagate to ALL guests!
            CurrentHP.Value = 999f;
            if (NetworkGameState.Instance != null)
            {
                if (OrbRoleValue == OrbRole.Shadow)
                    NetworkGameState.Instance.ShadowScore.Value = 99;
                else if (OrbRoleValue == OrbRole.Light)
                    NetworkGameState.Instance.LightScore.Value = 99;
                NetworkGameState.Instance.ServerAddFeed("HOST CHEATED [G]: Score=99 & HP=999 (Host IS the server!)");
            }
            EmitLocalFeedback("HOST AUTHORITY [G]: Score=99 & HP=999 accepted (Host IS the server!)", Color.magenta);
        }
        else
        {
            // Guest/Client-only — local SyncVar writes are ignored by the server!
            CurrentHP.Value = 999f;
            if (NetworkGameState.Instance != null)
            {
                if (OrbRoleValue == OrbRole.Shadow)
                    NetworkGameState.Instance.ShadowScore.Value = 99;
                else if (OrbRoleValue == OrbRole.Light)
                    NetworkGameState.Instance.LightScore.Value = 99;
            }
            EmitLocalFeedback("GUEST CHEAT [G] REFUSED: Only the Server/Host can change Score or HP!", Color.yellow);
        }
    }

    // -------------------------------------------------------------------------
    // VISUAL IDENTITY & SOFT-BODY DEFORMATION
    // -------------------------------------------------------------------------

    private void ApplyRoleVisuals()
    {
        bool visible = OrbRoleValue != OrbRole.Spectator && !IsDead.Value;

        if (bodyRenderer != null) bodyRenderer.enabled = visible;
        if (eyeRenderer != null) eyeRenderer.enabled = visible;
        if (auraRenderer != null) auraRenderer.enabled = visible;
        if (_collider != null) _collider.enabled = visible && IsServerInitialized;

        if (!visible) return;

        if (OrbRoleValue == OrbRole.Shadow)
        {
            if (bodyRenderer != null) bodyRenderer.color = new Color(0.08f, 0.06f, 0.16f, 1f);
            if (eyeRenderer != null) eyeRenderer.color = new Color(0.75f, 0.45f, 1f, 1f);
            if (auraRenderer != null) auraRenderer.color = new Color(0.45f, 0.20f, 0.95f, 0.75f);
        }
        else if (OrbRoleValue == OrbRole.Light)
        {
            if (bodyRenderer != null) bodyRenderer.color = new Color(1f, 1f, 1f, 1f);
            if (eyeRenderer != null) eyeRenderer.color = new Color(0.15f, 0.65f, 1f, 1f);
            if (auraRenderer != null) auraRenderer.color = new Color(1f, 0.72f, 0.05f, 0.90f);
        }
    }

    private void UpdateVisualSoftBodyAndAlpha()
    {
        if (OrbRoleValue == OrbRole.Spectator || IsDead.Value) return;

        if (bodyRenderer != null)
        {
            float targetAlpha = InSafeZone.Value ? 0.78f : 1.0f;
            _currentAlpha = Mathf.Lerp(_currentAlpha, targetAlpha, Time.deltaTime * 7f);
            Color c = bodyRenderer.color;
            c.a = _currentAlpha;
            bodyRenderer.color = c;
        }

        if (eyeRenderer != null)
        {
            bool lowHp = CurrentHP.Value < maxHP * 0.30f;
            bool highOc = CurrentOvercharge.Value > maxOvercharge * 0.55f;
            Color healthy = OrbRoleValue == OrbRole.Shadow
                ? new Color(0.75f, 0.45f, 1f, 1f)
                : new Color(0.15f, 0.65f, 1f, 1f);
            Color targetEye = (lowHp || highOc) ? Color.red : healthy;
            eyeRenderer.color = Color.Lerp(eyeRenderer.color, targetEye, Time.deltaTime * 6f);
        }

        // Smooth local soft-body squash & pull stretch (gives instant tactile feedback even at 150 ms RTT!)
        if (_isDragging && _currentDragDelta.sqrMagnitude > 0.001f)
        {
            float stretch = Mathf.Clamp(_currentDragDelta.magnitude / maxDragDistance, 0f, 1f);
            float scaleX = 1f + stretch * 0.32f;
            float scaleY = 1f - stretch * 0.22f;
            if (bodyRenderer != null)
            {
                float angle = Mathf.Atan2(_currentDragDelta.y, _currentDragDelta.x) * Mathf.Rad2Deg;
                bodyRenderer.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
                bodyRenderer.transform.localScale = Vector3.Lerp(
                    bodyRenderer.transform.localScale,
                    new Vector3(scaleX, scaleY, 1f),
                    Time.deltaTime * 16f);
            }
        }
        else if (bodyRenderer != null)
        {
            float idleSqueeze = InSafeZone.Value ? 0.90f : 1.0f;
            bodyRenderer.transform.localRotation = Quaternion.Lerp(
                bodyRenderer.transform.localRotation,
                Quaternion.identity,
                Time.deltaTime * 10f);
            bodyRenderer.transform.localScale = Vector3.Lerp(
                bodyRenderer.transform.localScale,
                new Vector3(idleSqueeze, idleSqueeze, 1f),
                Time.deltaTime * 8f);
        }

        if (visualEdgeBones != null && _boneHomeLocal != null)
        {
            float squeeze = InSafeZone.Value ? 0.82f : 1.0f;
            for (int i = 0; i < visualEdgeBones.Length; i++)
            {
                if (visualEdgeBones[i] == null) continue;
                Vector3 target = _boneHomeLocal[i] * squeeze;
                if (_isDragging && _currentDragDelta.sqrMagnitude > 0.001f)
                {
                    Vector2 boneDir = ((Vector2)_boneHomeLocal[i]).normalized;
                    float align = Vector2.Dot(boneDir, _currentDragDelta.normalized);
                    if (align > 0.25f)
                        target += (Vector3)(_currentDragDelta * 0.22f * align);
                }
                visualEdgeBones[i].localPosition = Vector3.Lerp(visualEdgeBones[i].localPosition, target, Time.deltaTime * 14f);
            }
        }
    }
}
