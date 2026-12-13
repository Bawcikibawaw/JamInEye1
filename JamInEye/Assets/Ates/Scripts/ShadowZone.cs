using UnityEngine;

public class ShadowZone : MonoBehaviour
{
    [Header("Shadow Physics")]
    public float shadowBrakingForce = 45f;
    public float suctionSpeed = 10f;

    [Header("Alignment")]
    [Tooltip("Optional: Assign a child object to define the exact center point. If empty, uses the collider's center.")]
    public Transform customAlignmentPoint;

    private Collider2D _zoneCollider;

    void Awake() => _zoneCollider = GetComponent<Collider2D>();

    void OnTriggerEnter2D(Collider2D other)
    {
        SlimeThrower player = other.GetComponent<SlimeThrower>();
        if (player == null) return;
        if (player.launchGraceTimer > 0f) return;

        player.AddShadow(_zoneCollider);
        player.EnterShadowColliderMode();
    }

    void OnTriggerStay2D(Collider2D other)
    {
        SlimeThrower player = other.GetComponent<SlimeThrower>();
        if (player == null) return;

        if (player.launchGraceTimer > 0f) return;

        // Fallback in case Enter was missed due to launch grace or spawn overlap
        player.AddShadow(_zoneCollider);
        player.EnterShadowColliderMode();

        if (player.IsDragging)
        {
            player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
            return;
        }

        if (player.canMoveWASD) return;

        Rigidbody2D rb = player.GetComponent<Rigidbody2D>();
        float speed = rb.linearVelocity.magnitude;
        float dt = Time.fixedDeltaTime;

        if (speed > player.stopThreshold)
        {
            rb.linearVelocity = Vector2.MoveTowards(
                rb.linearVelocity,
                Vector2.zero,
                dt * shadowBrakingForce
            );
        }
        else if (_zoneCollider.OverlapPoint(player.transform.position))
        {
            Vector2 targetXY = customAlignmentPoint != null
                ? (Vector2)customAlignmentPoint.position
                : (Vector2)_zoneCollider.bounds.center;

            // Frame-rate independent smooth suction inside FixedUpdate physics step
            float t = 1f - Mathf.Exp(-suctionSpeed * dt);
            rb.MovePosition(Vector2.Lerp(rb.position, targetXY, t));

            // Aggressively tuck the bones in (0.3f ratio) slightly faster than the body moves
            player.ForceBonesToSqueeze(0.3f, suctionSpeed * 1.5f);

            if (Vector2.Distance(rb.position, targetXY) < 0.15f && AreAllBonesInside(player))
                player.canMoveWASD = true;
        }
    }

    private bool AreAllBonesInside(SlimeThrower player)
    {
        if (!_zoneCollider.OverlapPoint(player.transform.position)) return false;
        foreach (var bone in player.edgeBones)
            if (bone != null && !_zoneCollider.OverlapPoint(bone.transform.position)) return false;
        return true;
    }

    void OnTriggerExit2D(Collider2D other)
    {
        SlimeThrower p = other.GetComponent<SlimeThrower>();
        if (p == null) return;

        if (p.IsDragging) return;

        if (other == p.GetComponent<Collider2D>())
        {
            p.RemoveShadow(_zoneCollider);
            if (p.activeShadows.Count == 0)
            {
                p.canMoveWASD = false;
                p.ExitShadowColliderMode();
            }
        }
    }
}
