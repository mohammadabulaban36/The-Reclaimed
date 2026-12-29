using UnityEngine;

public class MouseCamLook : MonoBehaviour
{
    public Transform playerBody;
    public Vector3 shoulderOffset = new Vector3(0.5f, 1.6f, 0f);
    public float distance = 2.5f;
    public float mouseSensitivity = 150f;
    public float minPitch = -20f;
    public float maxPitch = 60f;
    public float collisionRadius = 0.25f;
    public LayerMask collisionMask = ~0;

    [Header("Camera smoothing")]
    public bool enablePolishedCamera;
    [Min(0.01f)] public float lookSmoothTime = 0.055f;
    [Min(0.01f)] public float collisionReturnSmoothTime = 0.18f;
    [Min(0f)] public float collisionPadding = 0.05f;

    [Header("Dungeon tight-space camera")]
    [Min(0.02f)] public float dungeonNearClip = 0.045f;
    [Min(0.06f)] public float dungeonProbeRadius = 0.12f;
    [Min(0f)] public float wallReleaseDelay = 0.12f;
    [Min(0.5f)] public float minimumThirdPersonDistance = 1.35f;
    [Min(0.01f)] public float obstructionOrbitSmoothTime = 0.12f;
    [Min(0f)] public float obstructionExitMargin = 0.20f;

    [Header("Stair follow")]
    [Min(0.03f)] public float stairHeightSmoothTime = 0.19f;
    [Min(0.1f)] public float maxHeightLag = 0.40f;
    [Min(0f)] public float stairCameraLift = 0.16f;
    [Min(0.5f)] public float stairMinimumDistance = 1.15f;

    private static readonly float[] OrbitOffsets = { 0f, -25f, 25f, -50f, 50f, -80f, 80f, -110f, 110f, 180f };

    private readonly RaycastHit[] collisionHits = new RaycastHit[32];
    private readonly Collider[] overlapHits = new Collider[32];
    private Camera viewCamera;
    private CharacterController playerController;
    private float normalNearClip;
    private Vector3 currentArmDirection;
    private bool avoidanceActive;
    private bool orbitReturning;
    private float closeAimWeight;
    private float shoulderBlend;
    private float shoulderVelocity;
    private Vector3 chest;
    public Quaternion MovementHeading => Quaternion.Euler(0f, smoothYaw, 0f);

    private bool heightInitialized;
    private Vector3 previousPlayerPosition;
    private float filteredPlayerHeight;
    private float playerHeightVelocity;
    private float stairCameraHeightVelocity;
    private float stairAssistTimer;
    private float groundedGraceTimer;
    private float stairBlend;
    private float stairBlendVelocity;

    private float yaw;
    private float pitch = 15f;
    private float smoothYaw;
    private float smoothPitch;
    private float yawVelocity;
    private float pitchVelocity;
    private float currentDistance;
    private float distanceVelocity;
    private float releaseTimer;
    private bool armInitialized;

    void Start()
    {
        if (playerBody == null)
            return;

        Cursor.lockState = CursorLockMode.Locked;
        yaw = smoothYaw = playerBody.eulerAngles.y;
        pitch = smoothPitch = Mathf.Clamp(pitch, minPitch, maxPitch);
        currentDistance = Mathf.Max(0f, distance);
        viewCamera = GetComponent<Camera>();
        playerController = playerBody.GetComponent<CharacterController>();

        if (!enablePolishedCamera)
            return;

        // Orbit in world space. Turning the character must never rotate or scale
        // the camera before the next LateUpdate.
        transform.SetParent(null, true);
        transform.localScale = Vector3.one;
        if (viewCamera != null)
            normalNearClip = viewCamera.nearClipPlane;

        UpdateDungeonCamera(0f);
    }

    void LateUpdate()
    {
        if (PauseMenu.GameIsPaused || playerBody == null)
            return;

        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;

        if (!enablePolishedCamera)
        {
            yaw += Input.GetAxis("Mouse X") * mouseSensitivity * dt;
            pitch -= Input.GetAxis("Mouse Y") * mouseSensitivity * dt;
            pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
            UpdateOriginalCamera();
            return;
        }

        // Mouse axes already represent mouse movement for this frame.
        // Keep the old sensitivity at 60 FPS without frame-rate-dependent turns.
        // Do not orbit while the cursor is unlocked for a puzzle/menu.
        if (Cursor.lockState == CursorLockMode.Locked && !DungeonStoryPresentation.BlocksPause)
        {
            float sensitivity = mouseSensitivity / 60f;
            yaw += Input.GetAxis("Mouse X") * sensitivity;
            pitch -= Input.GetAxis("Mouse Y") * sensitivity;
            yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
        }

        smoothYaw = Mathf.SmoothDampAngle(smoothYaw, yaw, ref yawVelocity,
            lookSmoothTime, Mathf.Infinity, dt);
        smoothPitch = Mathf.SmoothDampAngle(smoothPitch, pitch, ref pitchVelocity,
            lookSmoothTime, Mathf.Infinity, dt);
        UpdateDungeonCamera(dt);
    }

    private void UpdateDungeonCamera(float dt)
    {
        Quaternion rotation = Quaternion.Euler(smoothPitch, smoothYaw, 0f);
        Quaternion heading = Quaternion.Euler(0f, smoothYaw, 0f);
        float heightOffset = UpdateFollowHeight(dt);
        bool hadArm = armInitialized;
        float near = Mathf.Min(normalNearClip > 0f ? normalNearClip : dungeonNearClip,
            Mathf.Max(0.02f, dungeonNearClip));
        if (viewCamera != null)
            viewCamera.nearClipPlane = near;

        // Use a fixed near plane, and size the collision volume to enclose
        // its corners even at wide aspect ratios.
        float minimumRadius = GetNearPlaneRadius(near);
        float radius = Mathf.Max(minimumRadius, Mathf.Min(collisionRadius, dungeonProbeRadius));

        // The upper center of the character capsule is the eye-height pivot.
        // Do not start a cast from a shoulder that might be inside a wall.
        Vector3 center = playerBody.position + Vector3.up * 0.9f;
        Vector3 eye = playerBody.position + Vector3.up * 1.2f;
        if (playerController != null && playerController.enabled)
        {
            Bounds bounds = playerController.bounds;
            center = bounds.center;
            float capsuleRadius = Mathf.Min(bounds.extents.x, bounds.extents.z);
            eye = center + Vector3.up * Mathf.Max(0f, bounds.extents.y - capsuleRadius);
        }

        // Prefer staying at eye height even if a tight space requires the
        // minimum radius; lowering the pivot first creates a jarring dip.
        if (IsBlocked(eye, radius))
            radius = minimumRadius;

        if (!TryGetAnchor(eye, center, radius, out Vector3 anchor))
        {
            // If geometry temporarily overlaps the entire anchor, keep the
            // last camera pose rather than hiding the player or blacking out.
            armInitialized = false;
            return;
        }

        chest = Vector3.Lerp(center, eye, 0.24f);
        // Probe the full shoulder offset even while centered. Probing the
        // corrected pose would repeatedly release and re-enter avoidance.
        Vector3 shoulder = heading * Vector3.right * shoulderOffset.x;
        // Collision origin remains the REAL player position, not the lagged
        // target, so smoothing cannot place the camera through a wall.
        Vector3 ideal = playerBody.position + heading * shoulderOffset
            - rotation * Vector3.forward * Mathf.Max(0f, distance)
            + Vector3.up * (heightOffset + stairCameraLift * stairBlend);

        Vector3 fullArm = ideal - anchor;
        float fullLength = fullArm.magnitude;
        float openLength = SweepDistance(anchor, fullArm.normalized, fullLength, radius);
        float targetBlend = Mathf.Max(stairBlend * 0.85f,
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f, 0.95f, fullLength - openLength)));
        shoulderBlend = hadArm ? Mathf.SmoothDamp(shoulderBlend, targetBlend,
            ref shoulderVelocity, targetBlend > shoulderBlend ? 0.09f : 0.32f,
            Mathf.Infinity, dt) : targetBlend;
        ideal -= shoulder * shoulderBlend;

        // Keep the normal over-the-shoulder view whenever it has room.
        // If a wall retracts it into the character, search nearby side and
        // elevated orbits instead. The player renderer is never disabled.
        Vector3 arm = ideal - anchor;
        float desired = arm.magnitude;
        Vector3 preferredDirection = desired > 0.0001f ? arm / desired : -(rotation * Vector3.forward);
        // During stairs, a slightly shorter rear view beats swinging around
        // the player at every step. Full-length framing returns afterward.
        float preferredMinimum = Mathf.Lerp(minimumThirdPersonDistance,
            Mathf.Min(minimumThirdPersonDistance, stairMinimumDistance), stairBlend);
        float minimum = Mathf.Min(Mathf.Max(0.5f, preferredMinimum), desired);
        float primaryLimit = SafeArmDistance(anchor, preferredDirection, desired, radius);
        float threshold = minimum + (avoidanceActive ? obstructionExitMargin : 0f);
        avoidanceActive = primaryLimit < Mathf.Min(threshold, desired);
        if (avoidanceActive)
            orbitReturning = true;
        else if (!armInitialized || Vector3.Angle(currentArmDirection, preferredDirection) < 1f)
            orbitReturning = false;

        Vector3 direction = preferredDirection;
        float limit = primaryLimit;
        if (avoidanceActive)
            FindClearOrbit(anchor, preferredDirection, desired, radius, minimum, ref direction, ref limit);

        // Blend toward the selected orbit while checking every intermediate
        // pose. Do not interpolate through a wall just to make the move smooth.
        if (armInitialized && dt > 0f && orbitReturning)
        {
            float orbitTime = Mathf.Lerp(obstructionOrbitSmoothTime,
                Mathf.Max(0.20f, obstructionOrbitSmoothTime), stairBlend);
            float blend = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, orbitTime));
            Vector3 blended = Vector3.Slerp(currentArmDirection, direction, blend).normalized;
            if (Vector3.Angle(blended, direction) < 0.5f)
                blended = direction;
            float blendedLimit = SafeArmDistance(anchor, blended, desired, radius);

            // If the intermediate direction would put the lens on the body,
            // use the safe side orbit immediately instead.
            if (blendedLimit >= minimum ||
                (limit < minimum && blendedLimit >= limit - 0.025f))
            {
                direction = blended;
                limit = blendedLimit;
            }
        }
        currentArmDirection = direction;

        // Retract immediately for safety. Extend only after a short clear
        // interval so tiny changes in edge contacts don't pump the camera.
        if (!armInitialized)
        {
            currentDistance = limit;
            distanceVelocity = 0f;
            armInitialized = true;
        }
        else if (limit < currentDistance)
        {
            if (currentDistance - limit > 0.025f)
                releaseTimer = wallReleaseDelay;
            currentDistance = limit;
            distanceVelocity = 0f;
        }
        else if (releaseTimer > 0f)
        {
            releaseTimer = Mathf.Max(0f, releaseTimer - dt);
            distanceVelocity = 0f;
        }
        else if (dt > 0f)
        {
            currentDistance = Mathf.SmoothDamp(currentDistance, limit,
                ref distanceVelocity, Mathf.Max(0.25f, collisionReturnSmoothTime),
                Mathf.Infinity, dt);
        }

        // As soon as a readable third-person angle is available, keep the
        // lens outside the character before easing back to the full distance.
        if (limit >= minimum && currentDistance < minimum)
        {
            currentDistance = minimum;
            distanceVelocity = 0f;
        }
        currentDistance = Mathf.Clamp(currentDistance, 0f, limit);
        // Check the actual damped endpoint as well, not only the full arm.
        float verifiedDistance = VisibleDistance(anchor, direction,
            VerifyEndpoint(anchor, direction, currentDistance, radius));
        if (verifiedDistance < currentDistance)
        {
            distanceVelocity = 0f;
            releaseTimer = wallReleaseDelay;
        }
        currentDistance = verifiedDistance;
        Vector3 position = anchor + direction * currentDistance;

        // If a collision has shifted the orbit while on stairs, the solved
        // camera Y may still jump. Damp that change only if the resulting
        // pose and its entire arm remain collision-free.
        if (hadArm && dt > 0f && stairBlend > 0.05f && (avoidanceActive || orbitReturning))
            position = SmoothSafeStairHeight(anchor, position, radius, dt);
        else
            stairCameraHeightVelocity = 0f;
        // A side orbit must look at the player, not continue pointing along
        // the blocked mouse-facing angle. The normal framing returns smoothly.
        float angle = Vector3.Angle(preferredDirection, position - anchor);
        float nearWeight = 1f - Mathf.InverseLerp(minimum, minimum + 0.55f, currentDistance);
        float aimTarget = Mathf.Max(nearWeight, Mathf.InverseLerp(2f, 25f, angle));
        aimTarget = Mathf.Max(aimTarget, 0.55f * stairBlend);
        float aimBlend = dt > 0f ? 1f - Mathf.Exp(-dt / Mathf.Lerp(0.12f, 0.19f, stairBlend)) : 1f;
        bool urgentAim = angle > 25f || currentDistance < minimum * 0.75f;
        closeAimWeight = urgentAim && aimTarget > closeAimWeight
            ? aimTarget : Mathf.Lerp(closeAimWeight, aimTarget, aimBlend);

        Vector3 playerFocus = Vector3.Lerp(center, eye, 0.35f)
            + Vector3.up * Mathf.Clamp(heightOffset, -0.18f, 0.18f);
        Vector3 towardPlayer = playerFocus - position;
        Quaternion finalRotation = rotation;
        if (towardPlayer.sqrMagnitude > 0.001f && closeAimWeight > 0.001f)
        {
            // Avoid a singular straight-down look direction.
            if (Vector3.ProjectOnPlane(towardPlayer, Vector3.up).sqrMagnitude < 0.001f)
                towardPlayer += heading * Vector3.forward * 0.025f;
            Quaternion playerLook = Quaternion.LookRotation(towardPlayer, Vector3.up);
            // Blend yaw and pitch separately to keep the horizon level.
            Vector3 look = playerLook.eulerAngles;
            finalRotation = Quaternion.Euler(
                Mathf.LerpAngle(smoothPitch, look.x, closeAimWeight),
                Mathf.LerpAngle(smoothYaw, look.y, closeAimWeight), 0f);
        }
        transform.SetPositionAndRotation(position, finalRotation);
    }

    private float UpdateFollowHeight(float dt)
    {
        Vector3 playerPosition = playerBody.position;
        Vector3 delta = playerPosition - previousPlayerPosition;
        if (!heightInitialized || dt <= 0f || delta.sqrMagnitude > 9f)
        {
            armInitialized = avoidanceActive = orbitReturning = false;
            shoulderVelocity = closeAimWeight = releaseTimer = distanceVelocity = 0f;
            previousPlayerPosition = playerPosition;
            filteredPlayerHeight = playerPosition.y;
            playerHeightVelocity = 0f;
            stairCameraHeightVelocity = 0f;
            groundedGraceTimer = 0f;
            stairAssistTimer = 0f;
            stairBlend = stairBlendVelocity = 0f;
            heightInitialized = true;
            return 0f;
        }

        previousPlayerPosition = playerPosition;
        bool grounded = playerController != null && playerController.isGrounded;
        groundedGraceTimer = grounded ? 0.18f : Mathf.Max(0f, groundedGraceTimer - dt);
        float horizontalMotion = new Vector2(delta.x, delta.z).magnitude;
        bool changingLevel = Mathf.Abs(delta.y) > dt * 0.45f && (grounded || delta.y < 0f);
        if (groundedGraceTimer > 0f && horizontalMotion > Mathf.Max(0.005f, dt * 0.15f) && changingLevel)
            stairAssistTimer = 0.42f;
        else
            stairAssistTimer = Mathf.Max(0f, stairAssistTimer - dt);

        stairBlend = Mathf.SmoothDamp(stairBlend, stairAssistTimer > 0f ? 1f : 0f,
            ref stairBlendVelocity, 0.14f, Mathf.Infinity, dt);
        stairBlend = Mathf.Clamp01(stairBlend);

        float smoothTime = Mathf.Lerp(0.10f, Mathf.Max(0.10f, stairHeightSmoothTime), stairBlend);
        filteredPlayerHeight = Mathf.SmoothDamp(filteredPlayerHeight, playerPosition.y,
            ref playerHeightVelocity, smoothTime, Mathf.Infinity, dt);
        filteredPlayerHeight = Mathf.Clamp(filteredPlayerHeight,
            playerPosition.y - maxHeightLag, playerPosition.y + maxHeightLag);
        return filteredPlayerHeight - playerPosition.y;
    }

    private Vector3 SmoothSafeStairHeight(Vector3 anchor, Vector3 position, float radius, float dt)
    {
        float y = Mathf.SmoothDamp(transform.position.y, position.y, ref stairCameraHeightVelocity,
            stairHeightSmoothTime, Mathf.Infinity, dt);
        Vector3 candidate = position;
        candidate.y = Mathf.Lerp(position.y, Mathf.Clamp(y,
            position.y - maxHeightLag, position.y + maxHeightLag), stairBlend);

        Vector3 arm = candidate - anchor;
        float length = arm.magnitude;
        float minimumReadable = Mathf.Min((position - anchor).magnitude,
            Mathf.Min(minimumThirdPersonDistance, stairMinimumDistance));
        if (length > 0.001f && length >= minimumReadable - 0.005f
            && SafeArmDistance(anchor, arm / length, length, radius) >= length - 0.001f
            && !IsBlocked(candidate, radius))
            return candidate;

        stairCameraHeightVelocity = 0f;
        return position;
    }

    private float SafeArmDistance(Vector3 anchor, Vector3 direction, float desired, float radius)
    {
        float safe = SweepDistance(anchor, direction, desired, radius);
        return VisibleDistance(anchor, direction, VerifyEndpoint(anchor, direction, safe, radius));
    }

    // An eye-height sweep can clear a railing while the torso is still hidden.
    private float VisibleDistance(Vector3 anchor, Vector3 direction, float length)
    {
        if (length <= 0f || ChestVisible(anchor + direction * length)) return length;
        float low = 0f, high = length;
        for (int i = 0; i < 6; i++)
        {
            float mid = (low + high) * 0.5f;
            if (ChestVisible(anchor + direction * mid)) low = mid;
            else high = mid;
        }
        return low;
    }

    private bool ChestVisible(Vector3 position)
    {
        Vector3 line = position - chest;
        float length = line.magnitude;
        return length < 0.001f || SweepDistance(chest, line / length, length, 0.055f) >= length;
    }

    private void FindClearOrbit(Vector3 anchor, Vector3 preferred, float desired,
        float radius, float minimum, ref Vector3 bestDirection, ref float bestLimit)
    {
        Vector3 horizontal = Vector3.ProjectOnPlane(preferred, Vector3.up);
        float horizontalLength = horizontal.magnitude;
        if (horizontalLength < 0.001f)
            horizontal = Quaternion.Euler(0f, smoothYaw, 0f) * Vector3.back;
        else
            horizontal /= horizontalLength;

        float originalSlope = Mathf.Clamp(preferred.y / Mathf.Max(0.15f, horizontalLength), -0.30f, 0.85f);
        float bestScore = OrbitScore(preferred, bestDirection, bestLimit, minimum);

        // The previous orbit is a valid candidate too, reducing left/right
        // oscillation when several paths have almost equal clearance.
        if (armInitialized)
        {
            float previousLimit = SafeArmDistance(anchor, currentArmDirection, desired, radius);
            ConsiderOrbit(preferred, currentArmDirection, previousLimit, minimum,
                ref bestDirection, ref bestLimit, ref bestScore);
        }

        foreach (float offset in OrbitOffsets)
        {
            // Reserve front-facing shots for cases with no usable rear view.
            if (Mathf.Abs(offset) > 90f && bestLimit >= minimum) break;
            Vector3 side = Quaternion.AngleAxis(offset, Vector3.up) * horizontal;
            int heightOptions = stairBlend > 0.1f ? 4 : 3;
            for (int height = 0; height < heightOptions; height++)
            {
                float slope = height == 0 ? originalSlope :
                    (height == 1 ? 0.20f : (height == 2 ? 0.72f : 1.10f));
                if (height != 0 && Mathf.Abs(slope - originalSlope) < 0.04f)
                    continue;
                Vector3 candidate = (side + Vector3.up * slope).normalized;
                float clearance = SafeArmDistance(anchor, candidate, desired, radius);
                ConsiderOrbit(preferred, candidate, clearance, minimum,
                    ref bestDirection, ref bestLimit, ref bestScore);
            }
        }

        // Only if every normal side orbit is too tight, try a steeper view
        // from above. It preserves the player better than an eye-level lens
        // against the back of the character.
        if (bestLimit < minimum)
        {
            foreach (float offset in OrbitOffsets)
            {
                Vector3 side = Quaternion.AngleAxis(offset, Vector3.up) * horizontal;
                Vector3 candidate = (side + Vector3.up * 1.65f).normalized;
                float clearance = SafeArmDistance(anchor, candidate, desired, radius);
                ConsiderOrbit(preferred, candidate, clearance, minimum,
                    ref bestDirection, ref bestLimit, ref bestScore);
            }
        }
    }

    private void ConsiderOrbit(Vector3 preferred, Vector3 candidate, float limit, float minimum,
        ref Vector3 bestDirection, ref float bestLimit, ref float bestScore)
    {
        float score = OrbitScore(preferred, candidate, limit, minimum);
        if (score <= bestScore) return;
        bestScore = score;
        bestDirection = candidate;
        bestLimit = limit;
    }

    private float OrbitScore(Vector3 preferred, Vector3 candidate, float limit, float minimum)
    {
        // Readable distance is more important than angular preference. Once
        // readable, favor the orbit closest to the user and the previous frame.
        float room = Mathf.Min(limit, minimum + 0.35f) / Mathf.Max(0.1f, minimum + 0.35f);
        float score = (limit >= minimum ? 20f : 0f) + room * 5f;
        score -= Vector3.Angle(preferred, candidate) * 0.024f;
        if (armInitialized)
            score -= Vector3.Angle(currentArmDirection, candidate) * Mathf.Lerp(0.008f, 0.016f, stairBlend);

        // Narrow stairs often have clear vertical room but little side room.
        // Prefer a higher rear view over changing the movement's camera yaw.
        if (stairBlend > 0.01f)
        {
            Vector3 preferredFlat = Vector3.ProjectOnPlane(preferred, Vector3.up);
            Vector3 candidateFlat = Vector3.ProjectOnPlane(candidate, Vector3.up);
            score -= Vector3.Angle(preferredFlat, candidateFlat) * 0.025f * stairBlend;
        }
        return score;
    }

    private void UpdateOriginalCamera()
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 focus = playerBody.position + rotation * Vector3.right * shoulderOffset.x
            + Vector3.up * shoulderOffset.y;
        Vector3 backward = -(rotation * Vector3.forward);
        float cameraDistance = distance;
        if (Physics.SphereCast(focus, collisionRadius, backward, out RaycastHit hit,
                distance, collisionMask, QueryTriggerInteraction.Ignore))
            cameraDistance = Mathf.Max(hit.distance, 0.3f);

        transform.SetPositionAndRotation(focus + backward * cameraDistance, rotation);
    }

    private float GetNearPlaneRadius(float near)
    {
        float fov = viewCamera != null ? viewCamera.fieldOfView : 64f;
        float aspect = viewCamera != null ? Mathf.Max(1f, viewCamera.aspect) : 1.78f;
        float h = near * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
        float w = h * aspect;
        return Mathf.Sqrt(near * near + h * h + w * w) + 0.012f;
    }

    private bool TryGetAnchor(Vector3 eye, Vector3 center, float radius, out Vector3 anchor)
    {
        anchor = eye;
        if (!IsBlocked(anchor, radius)) return true;
        // Try a small inward shift inside the top of the player's capsule
        // before dropping the camera height.
        float shift = 0f;
        if (playerController != null && playerController.enabled)
        {
            Vector3 extents = playerController.bounds.extents;
            shift = Mathf.Clamp(Mathf.Min(extents.x, extents.z) - radius - 0.015f,
                0f, 0.09f);
        }
        if (shift > 0.01f)
        {
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f;
                anchor = eye + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * shift;
                if (!IsBlocked(anchor, radius)) return true;
            }
        }
        anchor = Vector3.Lerp(eye, center, 0.5f);
        if (!IsBlocked(anchor, radius)) return true;
        anchor = center;
        return !IsBlocked(anchor, radius);
    }

    private bool IsEnvironment(Collider collider)
    {
        return collider != null && !collider.transform.IsChildOf(playerBody);
    }

    private bool IsBlocked(Vector3 point, float radius)
    {
        // Include doors on layer 10 and all other environment layers.
        int count = Physics.OverlapSphereNonAlloc(point, radius, overlapHits, ~0,
            QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (IsEnvironment(overlapHits[i])) return true;

        if (count == overlapHits.Length)
            foreach (Collider collider in Physics.OverlapSphere(point, radius, ~0, QueryTriggerInteraction.Ignore))
                if (IsEnvironment(collider)) return true;
        return false;
    }

    private float VerifyEndpoint(Vector3 from, Vector3 direction, float length, float radius)
    {
        if (length <= 0f || !IsBlocked(from + direction * length, radius))
            return length;

        float low = 0f, high = length;
        for (int i = 0; i < 8; i++)
        {
            float middle = (low + high) * 0.5f;
            if (IsBlocked(from + direction * middle, radius)) high = middle;
            else low = middle;
        }
        return low;
    }

    private float SweepDistance(Vector3 from, Vector3 direction, float length, float radius)
    {
        if (length <= 0f) return 0f;
        float safe = length;
        int count = Physics.SphereCastNonAlloc(from, radius, direction, collisionHits,
            length, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (IsEnvironment(collisionHits[i].collider))
                safe = Mathf.Min(safe, Mathf.Max(0f, collisionHits[i].distance - collisionPadding));

        if (count == collisionHits.Length)
            foreach (RaycastHit hit in Physics.SphereCastAll(from, radius, direction, length, ~0,
                         QueryTriggerInteraction.Ignore))
                if (IsEnvironment(hit.collider))
                    safe = Mathf.Min(safe, Mathf.Max(0f, hit.distance - collisionPadding));

        return safe;
    }

    void OnDisable()
    {
        if (enablePolishedCamera && viewCamera != null && normalNearClip > 0f)
            viewCamera.nearClipPlane = normalNearClip;
        armInitialized = false;
        avoidanceActive = false;
        orbitReturning = false;
        closeAimWeight = 0f;
        heightInitialized = false;
        stairCameraHeightVelocity = 0f;
    }
}
