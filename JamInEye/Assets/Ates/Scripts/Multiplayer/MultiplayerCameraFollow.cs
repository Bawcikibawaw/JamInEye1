using UnityEngine;

/// <summary>
/// Lightweight smooth 2D camera controller for JamInEye multiplayer levels.
/// Each client smoothly tracks their own orb (Shadow Orb or Light Orb);
/// spectators / dedicated server view track the leading orb or the level start.
/// </summary>
public class MultiplayerCameraFollow : MonoBehaviour
{
    public float smoothSpeed = 8f;
    public float cameraZ = -10f;
    public Vector2 defaultFallbackPos = Vector2.zero;

    private bool _snappedToPlayer;

    private void LateUpdate()
    {
        Transform target = ResolveTarget();
        Vector3 desired;

        if (target != null)
        {
            desired = new Vector3(target.position.x, target.position.y, cameraZ);
            if (!_snappedToPlayer)
            {
                transform.position = desired;
                _snappedToPlayer = true;
                return;
            }
        }
        else
        {
            _snappedToPlayer = false;
            Vector2 fallback = NetworkFinishLine.Instance != null
                ? NetworkFinishLine.Instance.shadowSpawnPosition
                : defaultFallbackPos;
            desired = new Vector3(fallback.x, fallback.y, cameraZ);
        }

        float t = 1f - Mathf.Exp(-smoothSpeed * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, desired, t);
    }

    private Transform ResolveTarget()
    {
        if (NetworkSlimePlayer.Local != null && NetworkSlimePlayer.Local.OrbRoleValue != OrbRole.Spectator)
            return NetworkSlimePlayer.Local.transform;

        // Spectator or Dedicated Server: follow the orb closest to the finish line
        Transform best = null;
        float bestDist = float.MaxValue;
        Vector2 finish = NetworkFinishLine.Instance != null
            ? (Vector2)NetworkFinishLine.Instance.transform.position
            : Vector2.zero;

        for (int i = 0; i < NetworkSlimePlayer.All.Count; i++)
        {
            NetworkSlimePlayer p = NetworkSlimePlayer.All[i];
            if (p == null || p.OrbRoleValue == OrbRole.Spectator) continue;
            float d = Vector2.Distance(p.transform.position, finish);
            if (d < bestDist)
            {
                bestDist = d;
                best = p.transform;
            }
        }

        return best;
    }
}
