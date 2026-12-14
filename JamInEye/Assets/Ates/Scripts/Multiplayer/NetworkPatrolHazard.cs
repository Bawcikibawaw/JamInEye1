using System.Collections.Generic;
using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// Server-authoritative patrolling Bright / Dark hazard (replaces local WaypointMover in multiplayer).
/// - Bright hazard (isBrightHazard = true): LETHAL to Shadow Orb, bounces Light Orb safely.
/// - Dark hazard (isBrightHazard = false): LETHAL to Light Orb, bounces Shadow Orb safely.
/// Position is simulated strictly on the server on OnTick and replicated to all clients & late joiners.
/// </summary>
public class NetworkPatrolHazard : NetworkBehaviour
{
    [Header("Asymmetric Hazard Type")]
    public bool isBrightHazard = true;

    [Header("Patrol Path (Server Authoritative)")]
    public Vector2[] waypoints = new Vector2[]
    {
        new Vector2(-3f, 2f),
        new Vector2(3f, 2f)
    };
    public float moveSpeed = 3.2f;
    public float hitRadius = 0.78f;

    [Header("Visuals")]
    public SpriteRenderer spriteRenderer;
    public float hopAmplitude = 0.08f;
    public float hopSpeed = 8f;

    public readonly SyncVar<bool> FacingLeft = new SyncVar<bool>(false);

    private int _targetIndex = 1;
    private int _direction = 1;
    private Vector3 _spriteBaseLocalPos;
    private readonly Dictionary<int, double> _bounceCooldowns = new Dictionary<int, double>();

    private void Awake()
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null)
            _spriteBaseLocalPos = spriteRenderer.transform.localPosition;

        FacingLeft.OnChange += OnFacingChanged;
        ApplyHazardTint();
    }

    private void OnDestroy()
    {
        FacingLeft.OnChange -= OnFacingChanged;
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
        if (waypoints != null && waypoints.Length > 0)
        {
            transform.position = new Vector3(waypoints[0].x, waypoints[0].y, 0f);
            _targetIndex = waypoints.Length > 1 ? 1 : 0;
            _direction = 1;
        }
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        ApplyHazardTint();
        if (spriteRenderer != null)
            spriteRenderer.flipX = FacingLeft.Value;
    }

    private void OnFacingChanged(bool prev, bool next, bool asServer)
    {
        if (spriteRenderer != null)
            spriteRenderer.flipX = next;
    }

    private void ApplyHazardTint()
    {
        if (spriteRenderer == null) return;
        // Clear visual contrast so both PC and mobile players instantly read Bright vs Dark hazards
        spriteRenderer.color = isBrightHazard
            ? new Color(1f, 0.98f, 0.85f, 1f)
            : new Color(0.14f, 0.10f, 0.22f, 1f);
    }

    private void Update()
    {
        // Purely cosmetic hop animation on clients
        if (spriteRenderer != null && spriteRenderer.transform != transform)
        {
            float bob = Mathf.Abs(Mathf.Sin(Time.time * hopSpeed)) * hopAmplitude;
            spriteRenderer.transform.localPosition = _spriteBaseLocalPos + new Vector3(0f, bob, 0f);
        }
    }

    private void OnTick()
    {
        if (!IsServerInitialized) return;
        if (NetworkGameState.Instance == null ||
            NetworkGameState.Instance.Phase.Value != (int)MatchPhase.Playing)
            return;

        float dt = (float)TimeManager.TickDelta;

        ServerAdvancePatrol(dt);
        ServerCheckPlayerHits();
    }

    private void ServerAdvancePatrol(float dt)
    {
        if (waypoints == null || waypoints.Length < 2) return;

        Vector2 current = transform.position;
        Vector2 target = waypoints[_targetIndex];
        Vector2 next = Vector2.MoveTowards(current, target, moveSpeed * dt);
        Vector2 delta = next - current;

        if (Mathf.Abs(delta.x) > 0.001f)
            FacingLeft.Value = delta.x < 0f;

        transform.position = new Vector3(next.x, next.y, 0f);

        if (Vector2.Distance(next, target) < 0.05f)
        {
            int nextIdx = _targetIndex + _direction;
            if (nextIdx >= waypoints.Length)
            {
                _direction = -1;
                nextIdx = _targetIndex + _direction;
            }
            else if (nextIdx < 0)
            {
                _direction = 1;
                nextIdx = _targetIndex + _direction;
            }
            _targetIndex = nextIdx;
        }
    }

    private void ServerCheckPlayerHits()
    {
        Vector2 myPos = transform.position;
        double now = TimeManager.TicksToTime(TimeManager.Tick);

        for (int i = 0; i < NetworkSlimePlayer.All.Count; i++)
        {
            NetworkSlimePlayer player = NetworkSlimePlayer.All[i];
            if (player == null || player.IsDead.Value || player.OrbRoleValue == OrbRole.Spectator)
                continue;

            float dist = Vector2.Distance(myPos, player.transform.position);
            if (dist <= hitRadius)
            {
                if (_bounceCooldowns.TryGetValue(player.OwnerId, out double until) && now < until)
                    continue;

                _bounceCooldowns[player.OwnerId] = now + 0.30;
                player.ServerHandleHazardContact(isBrightHazard, myPos);
            }
        }
    }
}
