using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Registers a 2D shadow region so the server can deterministically query whether any
/// world position is inside Shadow (safe for Shadow Orb, burning for Light Orb)
/// or in Sunlight (safe for Light Orb, burning for Shadow Orb).
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class NetworkShadowArea : MonoBehaviour
{
    public static readonly List<NetworkShadowArea> All = new List<NetworkShadowArea>();

    private Collider2D _col;

    public Collider2D Collider => _col;

    private void Awake()
    {
        _col = GetComponent<Collider2D>();
        if (_col != null)
            _col.isTrigger = true;
    }

    private void OnEnable()
    {
        if (!All.Contains(this))
            All.Add(this);
    }

    private void OnDisable()
    {
        All.Remove(this);
    }

    private static int _cachedShadowLayerMask = -1;

    public static bool IsPointInShadow(Vector2 worldPos)
    {
        // 1. Check real JamInEye level Shadow colliders on the "Shadows" layer
        if (_cachedShadowLayerMask == -1)
            _cachedShadowLayerMask = LayerMask.GetMask("Shadows");

        if (_cachedShadowLayerMask != 0 && Physics2D.OverlapPoint(worldPos, _cachedShadowLayerMask) != null)
            return true;

        // 2. Fallback: check manually registered NetworkShadowArea zones
        for (int i = All.Count - 1; i >= 0; i--)
        {
            NetworkShadowArea area = All[i];
            if (area == null || area._col == null)
            {
                All.RemoveAt(i);
                continue;
            }
            if (area._col.OverlapPoint(worldPos))
                return true;
        }
        return false;
    }
}
