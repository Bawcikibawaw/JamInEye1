// SlimeThrower.cs
using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;

[RequireComponent(typeof(Rigidbody2D))]
public class SlimeThrower : MonoBehaviour
{
    [Header("Flight & Physics")] public float launchForce = 35f;
    public float maxDragDistance = 4.0f;
    public float stopThreshold = 0.5f;
    public float airDrag = 1.5f;
    public float jumpPowerCost = 20f;

    [Header("Magnetic Pull (Anti-Pancake)")] [Range(5, 60)]
    public float boneElasticity = 35f;

    public float maxBoneDrift = 1.1f;

    [Header("Shadow Swimming")] public bool canMoveWASD = false;
    public float wasdSpeed = 15f;
    public List<Collider2D> activeShadows = new List<Collider2D>();
    [HideInInspector] public float launchGraceTimer = 0f;
    [HideInInspector] public float bounceGraceTimer = 0f;

    [Header("Visual Settings (Opacity Only)")]
    public float normalAlpha = 1.0f;

    public float swimmingAlpha = 0.3f;
    private float _currentAlpha = 1.0f;
    private float _currentSqueeze = 1.0f;

    [Header("Bones")] public Rigidbody2D[] edgeBones;
    public LineRenderer trajectoryLine;
    public int trajectoryPoints = 20;
    public float trajectoryTimeStep = 0.05f;

    [Header("Shadow Collider Settings")] public float normalColliderRadius = 0.3f;
    public float shadowColliderRadius = 1.2f;

    [Header("Bone Drag Physics")] public float dragBoneSpring = 140f;
    public float dragBoneDamping = 18f;
    public float dragBoneMaxForce = 80f;
    public float dragBoneMaxSpeed = 12f;
    public float dragAngleThreshold = 65f;
    public float homeSpringMultiplier = 0.7f;

    private Rigidbody2D _rb;
    private SpriteRenderer _mainSR;
    private Vector2[] _initialOffsets;
    private Rigidbody2D[] _edgeRBs;
    private Vector2 _dragStartScreen;
    private Vector2 _currentDragDelta;
    private Vector2 _wasdInput;
    private bool _isDragging, _isFlying;
    private int _playerLayer, _wallLayer;
    private PlayerStats _stats;
    private CircleCollider2D _centerCollider;

    public bool IsDragging => _isDragging;
    public void SqueezeBones(float ratio) => _currentSqueeze = ratio;

    public void EnterShadowColliderMode()
    {
        if (_centerCollider != null)
            _centerCollider.radius = shadowColliderRadius;

        foreach (var bone in edgeBones)
        {
            if (bone == null) continue;
            var col = bone.GetComponent<Collider2D>();
            if (col != null) col.enabled = false;
        }
    }

    public void ExitShadowColliderMode()
    {
        if (_centerCollider != null)
            _centerCollider.radius = normalColliderRadius;

        foreach (var bone in edgeBones)
        {
            if (bone == null) continue;
            var col = bone.GetComponent<Collider2D>();
            if (col != null) col.enabled = true;
        }
    }

    void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _mainSR = GetComponentInParent<SpriteRenderer>();
        _stats = GetComponent<PlayerStats>();
        _centerCollider = GetComponent<CircleCollider2D>();

        _playerLayer = gameObject.layer;
        _wallLayer = LayerMask.NameToLayer("Walls");

        _initialOffsets = new Vector2[edgeBones.Length];
        _edgeRBs = new Rigidbody2D[edgeBones.Length];

        _rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        _rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        for (int i = 0; i < edgeBones.Length; i++)
        {
            if (edgeBones[i] == null) continue;
            _initialOffsets[i] = edgeBones[i].transform.localPosition;
            _edgeRBs[i] = edgeBones[i].GetComponent<Rigidbody2D>();
            if (_edgeRBs[i] != null)
            {
                _edgeRBs[i].collisionDetectionMode = CollisionDetectionMode2D.Continuous;
                _edgeRBs[i].gravityScale = 0;
            }
        }
    }

    void OnDisable()
    {
        CancelDragging();
    }

    void Update()
    {
        transform.localPosition = new Vector3(transform.localPosition.x, transform.localPosition.y, 0f);

        // Block gameplay input while paused, fading, or frozen
        if (PauseMenu.IsPaused || Time.timeScale <= 0f || (FadeManager.Instance != null && FadeManager.Instance.IsFading))
        {
            _wasdInput = Vector2.zero;
            if (_isDragging) CancelDragging();
            return;
        }

        if (launchGraceTimer > 0f) launchGraceTimer -= Time.deltaTime;
        if (bounceGraceTimer > 0f) bounceGraceTimer -= Time.deltaTime;

        // Read WASD input in Update; physics forces run in FixedUpdate
        if (canMoveWASD && !_isDragging)
        {
            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");
            _wasdInput = new Vector2(h, v).normalized;
        }
        else
        {
            _wasdInput = Vector2.zero;
        }

        if (Input.GetMouseButtonDown(0) && !IsPointerOverUI())
            StartDragging();
        if (Input.GetMouseButton(0) && _isDragging)
            UpdateDragging();
        if (Input.GetMouseButtonUp(0) && _isDragging)
            Launch();

        UpdateVisuals();
    }

    void FixedUpdate()
    {
        if (PauseMenu.IsPaused || Time.timeScale <= 0f) return;

        if (_isFlying) UpdateFlightFixed();
        if (canMoveWASD && !_isDragging) HandleWASDFixed();

        UpdateBonePhysicsFixed();
    }

    private bool IsPointerOverUI()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    private void UpdateVisuals()
    {
        // Prune any destroyed shadow colliders
        for (int i = activeShadows.Count - 1; i >= 0; i--)
        {
            if (activeShadows[i] == null) activeShadows.RemoveAt(i);
        }

        if (_mainSR != null)
        {
            float targetAlpha = (activeShadows.Count > 0) ? swimmingAlpha : normalAlpha;
            _currentAlpha = Mathf.Lerp(_currentAlpha, targetAlpha, Time.deltaTime * 6f);
            Color c = _mainSR.color;
            c.a = _currentAlpha;
            _mainSR.color = c;
        }

        _currentSqueeze = Mathf.Lerp(_currentSqueeze, 1.0f, Time.deltaTime * 4f);
    }

    private void UpdateBonePhysicsFixed()
    {
        if (!_isDragging)
        {
            for (int i = 0; i < edgeBones.Length; i++)
            {
                Rigidbody2D boneRb = _edgeRBs[i];
                if (boneRb == null) continue;

                Vector2 homePos = _initialOffsets[i] * _currentSqueeze;
                ApplyIdleBoneSpring(boneRb, homePos, !_isFlying);
            }
        }
        else
        {
            // Visually stretch rear bones toward the drag direction while holding front bones near home
            Vector2 pullDirWorld = _currentDragDelta.sqrMagnitude > 0.0001f ? _currentDragDelta.normalized : Vector2.zero;
            Vector2 pullOffsetLocal = transform.InverseTransformVector(
                Vector2.ClampMagnitude(_currentDragDelta * 0.35f, maxBoneDrift));

            for (int i = 0; i < edgeBones.Length; i++)
            {
                Rigidbody2D boneRb = _edgeRBs[i];
                if (boneRb == null) continue;

                Vector2 homeLocal = _initialOffsets[i] * _currentSqueeze;
                bool isPulledBone = false;

                if (pullDirWorld != Vector2.zero && _initialOffsets[i].sqrMagnitude > 0.0001f)
                {
                    Vector2 boneDirWorld = transform.TransformDirection(_initialOffsets[i]).normalized;
                    float angle = Vector2.Angle(boneDirWorld, pullDirWorld);
                    isPulledBone = angle <= dragAngleThreshold;
                }

                Vector2 targetLocal = isPulledBone ? (homeLocal + pullOffsetLocal) : homeLocal;
                ApplyBoneSpringToLocalTarget(boneRb, targetLocal, isPulledBone);
            }
        }
    }

    private void ApplyIdleBoneSpring(Rigidbody2D boneRb, Vector2 targetLocal, bool stronglyDamp)
    {
        Vector2 targetWorld = transform.TransformPoint(targetLocal);
        Vector2 toTarget = targetWorld - boneRb.position;

        float spring = boneElasticity * 8f;
        float damping = stronglyDamp ? dragBoneDamping * 1.4f : dragBoneDamping;

        Vector2 force = toTarget * spring - boneRb.linearVelocity * damping;

        float maxForce = stronglyDamp ? dragBoneMaxForce : dragBoneMaxForce * 0.8f;
        if (force.magnitude > maxForce)
            force = force.normalized * maxForce;

        boneRb.AddForce(force, ForceMode2D.Force);

        if (stronglyDamp)
            boneRb.linearVelocity *= Mathf.Pow(0.9f, Time.fixedDeltaTime * 60f);
    }

    private void UpdateDragging()
    {
        _currentDragDelta = GetDragDeltaWorldLike();

        Vector2 launchDirWorld = _currentDragDelta.sqrMagnitude > 0.0001f ? (-_currentDragDelta).normalized : Vector2.zero;

        if (trajectoryLine != null)
            DrawTrajectory(_currentDragDelta.sqrMagnitude > 0.0001f
                ? launchDirWorld * (_currentDragDelta.magnitude * launchForce)
                : Vector2.zero);
    }

    private void ApplyBoneSpringToLocalTarget(Rigidbody2D boneRb, Vector2 targetLocal, bool isPulledBonePhase)
    {
        Vector2 targetWorld = transform.TransformPoint(targetLocal);
        Vector2 toTarget = targetWorld - boneRb.position;

        float spring = isPulledBonePhase ? dragBoneSpring : dragBoneSpring * homeSpringMultiplier;
        float damping = dragBoneDamping;

        Vector2 force = toTarget * spring - boneRb.linearVelocity * damping;

        if (force.magnitude > dragBoneMaxForce)
            force = force.normalized * dragBoneMaxForce;

        boneRb.AddForce(force, ForceMode2D.Force);

        if (boneRb.linearVelocity.magnitude > dragBoneMaxSpeed)
            boneRb.linearVelocity = boneRb.linearVelocity.normalized * dragBoneMaxSpeed;
    }

    private void Launch()
    {
        Vector2 delta = GetDragDeltaWorldLike();

        // Cancel cleanly without spending jump power if the player barely dragged
        if (delta.sqrMagnitude < 0.01f)
        {
            CancelDragging();
            return;
        }

        if (_stats != null && !_stats.ConsumeJumpPower(jumpPowerCost))
        {
            Debug.Log("Not enough power to jump!");
            CancelDragging();
            return;
        }

        _isDragging = false;
        _currentDragDelta = Vector2.zero;

        Vector2 launchVel = -delta * launchForce;

        if (_wallLayer != -1) Physics2D.IgnoreLayerCollision(_playerLayer, _wallLayer, false);
        ToggleColliders(true);

        _rb.bodyType = RigidbodyType2D.Dynamic;
        _rb.linearVelocity = launchVel;
        _rb.angularVelocity = 0f;

        for (int i = 0; i < edgeBones.Length; i++)
        {
            if (_edgeRBs[i] == null) continue;
            _edgeRBs[i].bodyType = RigidbodyType2D.Dynamic;
            _edgeRBs[i].linearVelocity = launchVel;
            _edgeRBs[i].MovePosition(transform.TransformPoint(_initialOffsets[i]));
        }

        _isFlying = true;
        canMoveWASD = false;
        launchGraceTimer = 0.5f;
        activeShadows.Clear();
        ExitShadowColliderMode();

        if (trajectoryLine != null) trajectoryLine.enabled = false;
        MainAudioManager.Instance?.Play("RelaseSFX");
    }

    private void HandleWASDFixed()
    {
        if (activeShadows.Count == 0)
        {
            canMoveWASD = false;
            return;
        }

        if (_wasdInput != Vector2.zero)
            _rb.AddForce(_wasdInput * (wasdSpeed * 60f * Time.fixedDeltaTime), ForceMode2D.Impulse);

        // Frame-rate independent damping matching 0.75 per 60Hz frame
        _rb.linearVelocity *= Mathf.Pow(0.75f, Time.fixedDeltaTime * 60f);

        bool inside = false;
        foreach (var s in activeShadows)
            if (s != null && s.OverlapPoint(_rb.position))
                inside = true;

        if (!inside && activeShadows.Count > 0 && activeShadows[0] != null)
        {
            Collider2D nearest = activeShadows[0];
            Vector2 closest = nearest.ClosestPoint(_rb.position);
            Vector2 pushDir = (closest - _rb.position).normalized;

            _rb.linearVelocity = Vector2.zero;
            _rb.AddForce(pushDir * (wasdSpeed * 2f), ForceMode2D.Impulse);
        }
    }

    private void StartDragging()
    {
        // Prevent mid-air freeze / slingshot exploit outside shadows
        if (_isFlying && activeShadows.Count == 0)
            return;

        _isDragging = true;
        _isFlying = false;
        canMoveWASD = false;
        _currentDragDelta = Vector2.zero;

        _rb.linearVelocity = Vector2.zero;
        _rb.angularVelocity = 0f;

        // Only kill edge bone velocities if inside a shadow
        // Outside shadow — keep momentum so bones carry the body naturally
        if (activeShadows.Count > 0)
        {
            for (int i = 0; i < _edgeRBs.Length; i++)
            {
                if (_edgeRBs[i] == null) continue;
                _edgeRBs[i].linearVelocity = Vector2.zero;
                _edgeRBs[i].angularVelocity = 0f;
            }
        }

        _dragStartScreen = Input.mousePosition;

        if (trajectoryLine != null) trajectoryLine.enabled = true;
        MainAudioManager.Instance?.Play("ShootSFX");
    }

    private void CancelDragging()
    {
        _isDragging = false;
        _currentDragDelta = Vector2.zero;
        if (trajectoryLine != null) trajectoryLine.enabled = false;
        if (_wallLayer != -1) Physics2D.IgnoreLayerCollision(_playerLayer, _wallLayer, false);
        ToggleColliders(true);
    }

    private Vector2 GetDragDeltaWorldLike()
    {
        Camera cam = Camera.main;
        if (cam == null) return Vector2.zero;

        Vector2 currentScreen = Input.mousePosition;
        Vector2 screenDelta = currentScreen - _dragStartScreen;

        float zDist = Mathf.Abs(cam.transform.position.z - transform.position.z);
        Vector3 a = cam.ScreenToWorldPoint(new Vector3(0f, 0f, zDist));
        Vector3 b = cam.ScreenToWorldPoint(new Vector3(screenDelta.x, screenDelta.y, zDist));

        return Vector2.ClampMagnitude((Vector2)(b - a), maxDragDistance);
    }

    private Vector2 GetMouseWorldPos()
    {
        Camera cam = Camera.main;
        if (cam == null) return transform.position;
        Vector3 m = Input.mousePosition;
        m.z = Mathf.Abs(cam.transform.position.z - transform.position.z);
        return cam.ScreenToWorldPoint(m);
    }

    private void ToggleColliders(bool s)
    {
        Collider2D col = GetComponent<Collider2D>();
        if (col != null) col.enabled = s;
    }

    void OnCollisionEnter2D(Collision2D col)
    {
        if (_isFlying) bounceGraceTimer = 0.25f;
    }

    private void UpdateFlightFixed()
    {
        // Frame-rate independent exponential air drag
        _rb.linearVelocity *= Mathf.Exp(-airDrag * Time.fixedDeltaTime);
        if (_rb.linearVelocity.magnitude <= 2f)
            _isFlying = false;
    }

    public void AddShadow(Collider2D c)
    {
        if (c != null && !activeShadows.Contains(c)) activeShadows.Add(c);
    }

    public void RemoveShadow(Collider2D c)
    {
        activeShadows.Remove(c);
    }

    void DrawTrajectory(Vector2 vel)
    {
        trajectoryLine.positionCount = trajectoryPoints;
        Vector2 p = transform.position;
        Vector2 stepVel = vel;
        float dragDecay = Mathf.Exp(-airDrag * trajectoryTimeStep);
        for (int i = 0; i < trajectoryPoints; i++)
        {
            trajectoryLine.SetPosition(i, new Vector3(p.x, p.y, transform.position.z));
            p += stepVel * trajectoryTimeStep;
            stepVel *= dragDecay;
        }
    }

    public void ForceBonesToSqueeze(float squeezeRatio, float tuckSpeed)
    {
        // Update the visual ratio so it seamlessly transitions back later
        _currentSqueeze = squeezeRatio;
        float dt = Time.inFixedTimeStep ? Time.fixedDeltaTime : Time.deltaTime;
        float t = 1f - Mathf.Exp(-tuckSpeed * dt);

        for (int i = 0; i < edgeBones.Length; i++)
        {
            if (_edgeRBs[i] == null) continue;

            // 1. Kill residual velocity so the spring physics don't fight the suction
            _edgeRBs[i].linearVelocity =
                Vector2.Lerp(_edgeRBs[i].linearVelocity, Vector2.zero, t);

            // 2. Calculate the tightly squeezed target position
            Vector2 targetWorld = transform.TransformPoint(_initialOffsets[i] * squeezeRatio);

            // 3. Forcefully move the bone towards the squeezed position
            _edgeRBs[i].MovePosition(Vector2.Lerp(_edgeRBs[i].position, targetWorld, t));
        }
    }

    public void ResetPhysicsState()
    {
        // 1. Reset flight, drag, and shadow states
        _isFlying = false;
        _isDragging = false;
        _currentDragDelta = Vector2.zero;
        _wasdInput = Vector2.zero;
        canMoveWASD = false;
        launchGraceTimer = 0f;
        bounceGraceTimer = 0f;
        _currentSqueeze = 1.0f;
        _currentAlpha = normalAlpha;
        activeShadows.Clear();
        ExitShadowColliderMode();

        if (trajectoryLine != null) trajectoryLine.enabled = false;
        if (_wallLayer != -1) Physics2D.IgnoreLayerCollision(_playerLayer, _wallLayer, false);
        ToggleColliders(true);

        // 2. Clear Bone 9 (The Eye)
        _rb.linearVelocity = Vector2.zero;
        _rb.angularVelocity = 0f;

        // 3. Clear all Edge Bones (0-7)
        for (int i = 0; i < _edgeRBs.Length; i++)
        {
            if (_edgeRBs[i] != null)
            {
                // Stop their movement immediately
                _edgeRBs[i].linearVelocity = Vector2.zero;
                _edgeRBs[i].angularVelocity = 0f;

                // SNAP them back to their circle positions relative to Bone 9
                // This prevents the "Rubber Band" pull from across the map
                edgeBones[i].transform.localPosition = _initialOffsets[i];
            }
        }
    }
}
