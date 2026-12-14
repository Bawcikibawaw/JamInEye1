using FishNet.Object;
using UnityEngine;

/// <summary>
/// Server-authoritative Finish Line placed at the end of the real JamInEye level.
/// Tracks live race progress (%) for both Shadow Orb and Light Orb, and awards victory
/// strictly on the server when the first living player enters the finish zone.
/// </summary>
public class NetworkFinishLine : NetworkBehaviour
{
    public static NetworkFinishLine Instance { get; private set; }

    [Header("Level Spawn & Race Geometry")]
    public Vector2 shadowSpawnPosition = Vector2.zero;
    public Vector2 lightSpawnPosition = new Vector2(2f, 0f);
    public Vector2 finishZoneSize = new Vector2(3.2f, 16f);

    [Header("Visuals")]
    public SpriteRenderer glowRenderer;

    private BoxCollider2D _finishCol;
    private float _pulseTime;
    private Color _baseColor = new Color(1f, 0.85f, 0.15f, 0.45f);

    private void Awake()
    {
        Instance = this;
        _finishCol = GetComponent<BoxCollider2D>();
        if (_finishCol != null)
            _finishCol.isTrigger = true;
        if (glowRenderer != null)
            _baseColor = glowRenderer.color;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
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

    private void Update()
    {
        if (glowRenderer != null)
        {
            _pulseTime += Time.deltaTime * 3.2f;
            float a = _baseColor.a + Mathf.Sin(_pulseTime) * 0.18f;
            glowRenderer.color = new Color(_baseColor.r, _baseColor.g, _baseColor.b, Mathf.Clamp01(a));
        }
    }

    private void OnTick()
    {
        if (!IsServerInitialized) return;
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gs.Phase.Value != (int)MatchPhase.Playing) return;

        Vector2 finishPos = transform.position;
        Vector2 raceDir = finishPos - shadowSpawnPosition;
        float totalDist = Mathf.Max(1f, raceDir.magnitude);
        Vector2 raceAxis = raceDir / totalDist;

        float shadowPct = 0f;
        float lightPct = 0f;

        for (int i = 0; i < NetworkSlimePlayer.All.Count; i++)
        {
            NetworkSlimePlayer p = NetworkSlimePlayer.All[i];
            if (p == null || p.OrbRoleValue == OrbRole.Spectator) continue;

            Vector2 pos = p.transform.position;
            float proj = Vector2.Dot(pos - shadowSpawnPosition, raceAxis);
            float pct = Mathf.Clamp01(proj / totalDist) * 100f;

            if (p.OrbRoleValue == OrbRole.Shadow)
                shadowPct = pct;
            else if (p.OrbRoleValue == OrbRole.Light)
                lightPct = pct;

            if (p.IsDead.Value) continue;

            if (IsInsideFinish(pos))
            {
                if (p.OrbRoleValue == OrbRole.Shadow) shadowPct = 100f;
                else if (p.OrbRoleValue == OrbRole.Light) lightPct = 100f;

                gs.ShadowProgress.Value = shadowPct;
                gs.LightProgress.Value = lightPct;
                gs.ServerPlayerReachedFinish(p.OrbRoleValue);
                return;
            }
        }

        gs.ShadowProgress.Value = shadowPct;
        gs.LightProgress.Value = lightPct;
    }

    public bool IsInsideFinish(Vector2 worldPos)
    {
        if (_finishCol != null && _finishCol.OverlapPoint(worldPos))
            return true;

        Vector2 center = transform.position;
        Vector2 half = finishZoneSize * 0.5f;
        return Mathf.Abs(worldPos.x - center.x) <= half.x &&
               Mathf.Abs(worldPos.y - center.y) <= half.y;
    }
}
