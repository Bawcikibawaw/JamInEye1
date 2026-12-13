using FishNet.Object;
using FishNet.Object.Synchronizing;
using UnityEngine;

/// <summary>
/// Server-authoritative neutral collectible ("Eclipse Orb") that both Shadow and Light players race to grab.
/// Only the server validates pickup, awards +1 score, and moves the orb to the next arena spawn point.
/// </summary>
public class NetworkEclipseGoal : NetworkBehaviour
{
    public static NetworkEclipseGoal Instance { get; private set; }

    [Header("Pickup Settings")]
    public float pickupRadius = 0.9f;
    public Vector2[] spawnPoints = new Vector2[]
    {
        new Vector2(0f, 0f),
        new Vector2(0f, 3.8f),
        new Vector2(0f, -3.8f),
        new Vector2(-4.5f, 2.8f),
        new Vector2(4.5f, -2.8f),
        new Vector2(-4.5f, -2.8f),
        new Vector2(4.5f, 2.8f)
    };

    public readonly SyncVar<Vector2> CurrentSpawnPosition = new SyncVar<Vector2>(Vector2.zero);

    private int _spawnIndex;
    private float _pulseTime;
    private Vector3 _baseScale = Vector3.one;

    private void Awake()
    {
        Instance = this;
        _baseScale = transform.localScale;
        CurrentSpawnPosition.OnChange += OnSpawnPosChanged;
    }

    private void OnDestroy()
    {
        CurrentSpawnPosition.OnChange -= OnSpawnPosChanged;
        if (Instance == this)
            Instance = null;
    }

    public override void OnStartServer()
    {
        base.OnStartServer();
        _spawnIndex = 0;
        ApplyServerPosition(0);
    }

    public override void OnStartClient()
    {
        base.OnStartClient();
        transform.position = new Vector3(CurrentSpawnPosition.Value.x, CurrentSpawnPosition.Value.y, 0f);
    }

    private void OnSpawnPosChanged(Vector2 prev, Vector2 next, bool asServer)
    {
        transform.position = new Vector3(next.x, next.y, 0f);
    }

    private void Update()
    {
        _pulseTime += Time.deltaTime * 3.5f;
        float s = 1f + Mathf.Sin(_pulseTime) * 0.12f;
        transform.localScale = _baseScale * s;
        transform.Rotate(0f, 0f, 45f * Time.deltaTime);
    }

    public void ServerRespawnAtNextPoint()
    {
        if (!IsServerInitialized || spawnPoints == null || spawnPoints.Length == 0) return;
        _spawnIndex = (_spawnIndex + 1) % spawnPoints.Length;
        ApplyServerPosition(_spawnIndex);
    }

    private void ApplyServerPosition(int idx)
    {
        if (spawnPoints == null || spawnPoints.Length == 0) return;
        Vector2 p = spawnPoints[Mathf.Clamp(idx, 0, spawnPoints.Length - 1)];
        CurrentSpawnPosition.Value = p;
        transform.position = new Vector3(p.x, p.y, 0f);
    }
}
