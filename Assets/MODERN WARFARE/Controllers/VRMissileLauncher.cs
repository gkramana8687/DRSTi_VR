using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using Unity.XR.CoreUtils;
using DRSTi;

[RequireComponent(typeof(LineRenderer))]
public class VRMissileLauncher : MonoBehaviour
{
    [Header("=== MISSILE & LAUNCH POINT ===")]
    public GameObject missilePrefab;
    public Transform launchPoint;

    [Header("=== EFFECT SIZES ===")]
    [Tooltip("Scale of the launch flash and in-flight smoke trail.")]
    public float realEffectScale = 3f;
    [Tooltip("Scale of the impact explosion effect.")]
    public float explosionScale = 10f;

    [Header("=== MAP SYMBOLS ===")]
    [Tooltip("Add marker pins (battery, targets, missile) and a missile tag that grow with distance so they stay visible. They don't change any of your own objects.")]
    public bool scaleMarkersWithDistance = true;
    [Tooltip("Pin height as a fraction of viewing distance.")]
    public float pinSizePerMeter = 0.025f;
    public Color batteryPinColor = new Color(0.2f, 0.6f, 1f);
    public Color missilePinColor = new Color(1f, 0.6f, 0.1f);

    [Header("=== TRAINING SYSTEMS ===")]
    [Tooltip("Add targets & scoring, the VR fire-control console, the missile parameter panel and session logging.")]
    public bool enableTraining = true;

    [Header("=== VISUAL SCALING ===")]
    [Tooltip("Size multiplier for the flying missile.")]
    public float missileVisualScale = 10f;
    [Tooltip("Thickness of the trajectory line (metres). Used as the minimum when 'Line Width Grows With Distance' is on.")]
    public float trajectoryLineWidth = 3f;
    [Tooltip("Widen the trajectory line with distance from your eyes so it stays visible from far away. Never thinner than 'Trajectory Line Width'.")]
    public bool lineWidthGrowsWithDistance = true;
    [Tooltip("Line width as a fraction of viewing distance (0.0025 = 2.5 m per km).")]
    public float lineWidthPerMeter = 0.0025f;
    [Tooltip("Size of a custom landing impact marker.")]
    public float impactMarkerScale = 15f;

    [Header("=== TERRAIN (ground checks and the 'Snap To Terrain' menu) ===")]
    [Tooltip("Layers treated as ground (terrain needs a MeshCollider / TerrainCollider).")]
    public LayerMask terrainMask = ~0;
    [Tooltip("Gap between the bottom of the battery and the terrain when you use 'Snap To Terrain' (metres).")]
    public float groundClearance = 0f;

    [Header("=== TURRET MECHANICAL PIVOTS ===")]
    public Transform turretBasePivot;
    public Transform launcherPitchPivot;
    public float pivotTurnSpeed = 90f;

    [Header("=== Y-AXIS ROTATION (TURRET AIM DIRECTION) ===")]
    public float yawTurnSpeed = 60f;
    public float currentYaw = 0f;

    [Header("=== RANGE & ANGLE/HEIGHT PARAMETERS ===")]
    public float currentRange = 250f;
    public float minRange = 10f;
    public float maxRange = 3000f;
    public float rangeAdjustSpeed = 150f;
    public float currentMaxHeight = 120f;
    public float minHeight = 5f;
    public float maxHeight = 1500f;
    public float heightAdjustSpeed = 80f;

    [Header("=== TRAJECTORY PREDICTION ===")]
    public LineRenderer trajectoryLine;
    public int trajectoryResolution = 100;
    public bool stopAtImpact = true;
    public LayerMask collisionMask = ~0;
    [Tooltip("Optional custom marker. If empty, a crosshair is generated at the impact point.")]
    public GameObject impactMarker;
    [Tooltip("Show the red crosshair at the predicted impact point while aiming.")]
    public bool showImpactCrosshair = false;
    public float crosshairSize = 25f;
    public float crosshairLineWidth = 1.5f;
    public Color crosshairColor = Color.red;
    [Tooltip("How far below the launch height the predicted arc may descend (for targets in valleys).")]
    public float maxDropBelowLaunch = 500f;
    public bool hideTrajectoryWhenNotAiming = true;

    [Header("=== XR LOCOMOTION INTERCEPTION ===")]
    public Behaviour[] locomotionProvidersToDisable;

    [Header("=== PARTICLES & SOUNDS ===")]
    public GameObject launchVFXPrefab;
    public float launchParticleSizeMultiplier = 4f;
    public GameObject inFlightTrailPrefab;
    public float trailParticleSizeMultiplier = 3f;
    public GameObject explosionVFXPrefab;
    public AudioClip launchSFXClip;
    [Tooltip("Used only when 'Use Synthetic Explosion Sound' is off.")]
    public AudioClip explosionSFXClip;
    [Tooltip("Generate a deep explosion boom in code (the project has no explosion sound file).")]
    public bool useSyntheticExplosionSound = true;
    [Tooltip("Delay the explosion sound by distance / 343 m/s, like a real blast heard from afar.")]
    public bool delaySoundBySpeedOfSound = true;
    [Tooltip("Loudness of the launch sound (1 = normal, above 1 = amplified).")]
    public float launchVolume = 2.5f;
    [Tooltip("Loudness of the impact explosion (1 = normal, above 1 = amplified).")]
    public float impactVolume = 2.5f;
    [Tooltip("Play launch/impact sounds in 3D at their location. Off = always heard at full loudness (needed for the far overview).")]
    public bool positionalSound = false;

    [Header("=== FIRING & COOLDOWN ===")]
    public float fireRate = 1.5f;
    private float nextFireTime = 0f;

    [Header("=== LOADED MISSILE ON THE RAIL ===")]
    public bool showLoadedMissile = true;
    public float reloadDelay = 0f;
    public Vector3 loadedMissileOffset = Vector3.zero;
    public Vector3 loadedMissileRotationOffset = Vector3.zero;
    public float loadedMissileScale = 1f;
    public bool hideSourceMissileObject = true;

    // ---------------- Public read-only state (used by HUD, targets, logger) ----------------
    public event Action<ShotRecord> MissileFired;
    public event Action<ShotRecord> MissileImpacted;

    public TargetRange Range { get; private set; }
    public ShotRecord ActiveShot { get; private set; }
    public Rigidbody ActiveMissileBody { get; private set; }
    public ShotRecord LastShot { get; private set; }
    public int ShotsFired { get; private set; }
    public bool IsAiming => isAiming;
    public float Yaw => currentYaw;
    public float RangeSet => currentRange;
    public float ApexSet => currentMaxHeight;
    public float ElevationDeg { get; private set; }
    public float LaunchSpeed { get; private set; }
    public float PredictedTOF { get; private set; }
    public bool HasPredictedImpact { get; private set; }
    public Vector3 PredictedImpact { get; private set; }
    public float ReloadRemaining => Mathf.Max(0f, nextFireTime - Time.time);
    public Vector3 LaunchPosition => launchPoint != null ? launchPoint.position : transform.position;

    // ---------------- Internal ----------------
    private InputDevice rightController;
    private InputDevice leftController;
    private bool wasFireButtonPressed = false;
    private bool isAiming = false;
    private float lastShotTime;

    private GameObject loadedMissile;
    private float reloadReadyTime = 0f;
    private Vector3 sourceMissileWorldScale = Vector3.one;

    private readonly List<Vector3> predPoints = new List<Vector3>();
    private Vector3 predNormal = Vector3.up;
    private static readonly RaycastHit[] hitBuffer = new RaycastHit[64];
    private bool generatedCrosshair = false;

    private float EffectScale => realEffectScale;
    private float ExplosionScaleValue => explosionScale;

    // =====================================================================
    void Start()
    {
        InitializeControllers();
        if (launchPoint == null) launchPoint = transform;

        if (missilePrefab != null)
        {
            sourceMissileWorldScale = missilePrefab.transform.lossyScale;
            if (hideSourceMissileObject && missilePrefab.scene.IsValid())
                missilePrefab.SetActive(false);
        }

        if (showLoadedMissile)
            SpawnLoadedMissile();

        if (impactMarker == null && showImpactCrosshair)
            impactMarker = CreateCrosshair();

        if (trajectoryLine == null) trajectoryLine = GetComponent<LineRenderer>();
        if (trajectoryLine != null)
        {
            trajectoryLine.useWorldSpace = true;
            if (trajectoryLine.sharedMaterial == null)
                trajectoryLine.sharedMaterial = MatUtil.Make(new Color(1f, 0.85f, 0.1f), true);
            ApplyLineWidth();
        }

        if (scaleMarkersWithDistance)
            MapSymbol.CreatePin(transform, batteryPinColor, pinSizePerMeter, "BatteryPin");

        if (locomotionProvidersToDisable == null || locomotionProvidersToDisable.Length == 0)
            FindLocomotionProviders();

        if (enableTraining)
        {
            // Note: Unity objects must not be used with '??' (fake-null in the Editor).
            Range = GetOrAdd<TargetRange>();
            Range.launcher = this;
            GetOrAdd<LaunchHUD>().launcher = this;
            GetOrAdd<SessionLogger>().launcher = this;
        }

        lastShotTime = Time.time;
        SetAimingState(false);
    }

    void Update()
    {
        if (!rightController.isValid || !leftController.isValid)
            InitializeControllers();

        HandleAimAndMovementSwitching();
        HandleFiringInput();
        ComputePrediction();

        if (isAiming)
            UpdateTurretPivots();

        if (isAiming || !hideTrajectoryWhenNotAiming)
            RenderPrediction();

        if (showLoadedMissile && loadedMissile == null && Time.time >= reloadReadyTime)
            SpawnLoadedMissile();
    }

    void LateUpdate()
    {
        if (loadedMissile != null)
            PlaceLoadedMissile(loadedMissile.transform);
    }

    private T GetOrAdd<T>() where T : Component
    {
        T c = GetComponent<T>();
        if (c == null) c = gameObject.AddComponent<T>();
        return c;
    }

    // =====================================================================
    // Input
    // =====================================================================
    private void InitializeControllers()
    {
        var rightDevices = new List<InputDevice>();
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller, rightDevices);
        if (rightDevices.Count > 0) rightController = rightDevices[0];

        var leftDevices = new List<InputDevice>();
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller, leftDevices);
        if (leftDevices.Count > 0) leftController = leftDevices[0];
    }

    private void FindLocomotionProviders()
    {
        var foundList = new List<Behaviour>();
        foreach (var s in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (s == null) continue;
            string typeName = s.GetType().Name;
            if (typeName.Contains("MoveProvider") || typeName.Contains("TurnProvider") ||
                typeName.Contains("TeleportationProvider") || typeName.Contains("Locomotion"))
                foundList.Add(s);
        }
        locomotionProvidersToDisable = foundList.ToArray();
    }

    private void HandleAimAndMovementSwitching()
    {
        rightController.TryGetFeatureValue(CommonUsages.trigger, out float rightTrigger);
        bool triggerPressed = rightTrigger > 0.25f;
        if (triggerPressed != isAiming) SetAimingState(triggerPressed);

        if (!isAiming) return;

        rightController.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 rightStick);
        if (Mathf.Abs(rightStick.x) > 0.15f)
        {
            currentYaw += rightStick.x * yawTurnSpeed * Time.deltaTime;
            currentYaw = Mathf.Repeat(currentYaw, 360f);
        }
        if (Mathf.Abs(rightStick.y) > 0.15f)
            currentRange = Mathf.Clamp(currentRange + rightStick.y * rangeAdjustSpeed * Time.deltaTime, minRange, maxRange);

        leftController.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 leftStick);
        if (Mathf.Abs(leftStick.y) > 0.15f)
            currentMaxHeight = Mathf.Clamp(currentMaxHeight + leftStick.y * heightAdjustSpeed * Time.deltaTime, minHeight, maxHeight);
    }

    private void SetAimingState(bool aiming)
    {
        isAiming = aiming;

        if (locomotionProvidersToDisable != null)
            foreach (var provider in locomotionProvidersToDisable)
                if (provider != null) provider.enabled = !aiming;

        if (hideTrajectoryWhenNotAiming)
        {
            if (trajectoryLine != null) trajectoryLine.enabled = aiming;
            if (impactMarker != null && !aiming) impactMarker.SetActive(false);
        }
    }

    private void HandleFiringInput()
    {
        rightController.TryGetFeatureValue(CommonUsages.primaryButton, out bool isFirePressed);
        bool tideHold = DRSTi.TideAlarm.Instance != null && DRSTi.TideAlarm.Instance.BlocksFiring;
        if (isFirePressed && !wasFireButtonPressed && Time.time >= nextFireTime && !tideHold)
        {
            FireMissile();
            nextFireTime = Time.time + fireRate;
        }
        wasFireButtonPressed = isFirePressed;

        // Left controller: X = new set of targets, Y = reset score.
        leftController.TryGetFeatureValue(CommonUsages.primaryButton, out bool xPressed);
        leftController.TryGetFeatureValue(CommonUsages.secondaryButton, out bool yPressed);
        if (Range != null)
        {
            if (xPressed && !wasXPressed) Range.RespawnAll();
            if (yPressed && !wasYPressed) Range.ResetScore();
        }
        wasXPressed = xPressed;
        wasYPressed = yPressed;
    }

    private bool wasXPressed, wasYPressed;

    // Help text for the HUD panels (describes the controls above; no effect on behaviour).
    public string AimHint => "hold right TRIGGER to aim";
    public string FireHint => "press A to fire";

    public string ControlsHelp()
    {
        return
            "<b>Hold RIGHT TRIGGER</b>   aim\n" +
            "  <b>Right stick</b> left / right   azimuth\n" +
            "  <b>Right stick</b> up / down      range\n" +
            "  <b>Left stick</b>  up / down      apex height\n" +
            "<b>A</b> (right)   fire\n" +
            "<b>X</b> (left)   new targets      <b>Y</b> (left)   reset score";
    }

    // =====================================================================
    // Ballistics
    // =====================================================================
    /// <summary>
    /// Launch velocity that lands the missile exactly 'currentRange' metres away (horizontally) on the
    /// terrain, peaking 'currentMaxHeight' above the launch point. Accounts for the target ground
    /// being higher or lower than the launcher, so the impact range always matches the setting.
    /// </summary>
    public Vector3 CalculateLaunchVelocity()
    {
        Vector3 forward = Quaternion.Euler(0f, currentYaw, 0f) * Vector3.forward;
        float g = Mathf.Abs(Physics.gravity.y);
        Vector3 start = launchPoint != null ? launchPoint.position : transform.position;

        // Height of the ground at the set range, relative to the launch point.
        float dy = 0f;
        if (GroundHeightAt(start + forward * currentRange, out float gy)) dy = gy - start.y;

        float h = Mathf.Max(currentMaxHeight, 1f, dy + 1f);       // apex must clear the target height
        float vy = Mathf.Sqrt(2f * g * h);
        float tUp = vy / g;
        float tDown = Mathf.Sqrt(2f * (h - dy) / g);
        float vxz = currentRange / (tUp + tDown);
        return forward * vxz + Vector3.up * vy;
    }

    private void ComputePrediction()
    {
        if (launchPoint == null) return;

        Vector3 startPos = launchPoint.position;
        Vector3 v0 = CalculateLaunchVelocity();
        Vector3 gravity = Physics.gravity;
        float g = Mathf.Abs(gravity.y);

        LaunchSpeed = v0.magnitude;
        ElevationDeg = Mathf.Atan2(v0.y, new Vector2(v0.x, v0.z).magnitude) * Mathf.Rad2Deg;

        float drop = Mathf.Max(0f, maxDropBelowLaunch);
        float totalFlightTime = (v0.y + Mathf.Sqrt(v0.y * v0.y + 2f * g * drop)) / g;
        if (totalFlightTime <= 0.1f) totalFlightTime = 2f * v0.y / g;

        int res = Mathf.Max(2, trajectoryResolution);
        float stepTime = totalFlightTime / (res - 1);

        predPoints.Clear();
        predPoints.Add(startPos);
        Vector3 currentPos = startPos;
        bool hit = false;
        Vector3 hitPoint = startPos;
        float tof = totalFlightTime;
        predNormal = Vector3.up;

        for (int i = 1; i < res; i++)
        {
            float t = i * stepTime;
            Vector3 nextPos = startPos + v0 * t + 0.5f * gravity * (t * t);
            Vector3 seg = nextPos - currentPos;
            float len = seg.magnitude;

            if (len > 1e-4f && RaycastIgnoringLauncher(currentPos, seg / len, len, collisionMask, out RaycastHit h))
            {
                predPoints.Add(h.point);
                if (!hit) // the first ground contact is the impact
                {
                    predNormal = h.normal;
                    hitPoint = h.point;
                    tof = (i - 1) * stepTime + stepTime * (h.distance / len);
                    hit = true;
                }
                if (stopAtImpact) break;
            }
            predPoints.Add(nextPos);
            currentPos = nextPos;
        }

        HasPredictedImpact = hit;
        PredictedImpact = hit ? hitPoint : currentPos;
        PredictedTOF = tof;
    }

    private void RenderPrediction()
    {
        if (trajectoryLine != null)
        {
            ApplyLineWidth();
            trajectoryLine.positionCount = predPoints.Count;
            for (int i = 0; i < predPoints.Count; i++) trajectoryLine.SetPosition(i, predPoints[i]);
        }

        // Follow the Inspector tick box live (also when changed during Play).
        if (showImpactCrosshair && impactMarker == null)
            impactMarker = CreateCrosshair();
        else if (!showImpactCrosshair && generatedCrosshair && impactMarker != null)
        {
            Destroy(impactMarker);
            impactMarker = null;
            generatedCrosshair = false;
        }

        if (impactMarker == null) return;
        float markerSize = generatedCrosshair ? crosshairSize : impactMarkerScale;
        impactMarker.transform.localScale = Vector3.one * markerSize;
        if (generatedCrosshair)
            foreach (var lr in impactMarker.GetComponentsInChildren<LineRenderer>(true))
                lr.widthMultiplier = crosshairLineWidth * markerSize / Mathf.Max(0.01f, crosshairSize);

        if (predPoints.Count == 0) { impactMarker.SetActive(false); return; }
        impactMarker.SetActive(true);
        if (HasPredictedImpact)
        {
            impactMarker.transform.position = PredictedImpact + predNormal * 0.5f;
            impactMarker.transform.rotation = Quaternion.FromToRotation(Vector3.up, predNormal);
        }
        else
        {
            impactMarker.transform.position = PredictedImpact;
            impactMarker.transform.rotation = Quaternion.identity;
        }
    }

    private void ApplyLineWidth()
    {
        if (trajectoryLine == null) return;
        if (lineWidthGrowsWithDistance && predPoints.Count > 1 && HmdCamera.Get() != null)
        {
            // Width along the arc follows the distance from the headset, so it looks equally thick everywhere.
            var curve = new AnimationCurve();
            int n = predPoints.Count;
            for (int k = 0; k < 5; k++)
            {
                float u = k / 4f;
                Vector3 pt = predPoints[Mathf.Min(n - 1, Mathf.RoundToInt(u * (n - 1)))];
                curve.AddKey(u, Mathf.Max(trajectoryLineWidth, MapSymbol.ViewDistance(pt) * lineWidthPerMeter));
            }
            trajectoryLine.widthMultiplier = 1f;
            trajectoryLine.widthCurve = curve;
        }
        else
        {
            trajectoryLine.widthMultiplier = 1f;
            trajectoryLine.startWidth = trajectoryLineWidth;
            trajectoryLine.endWidth = trajectoryLineWidth;
        }
    }

    // =====================================================================
    // Firing
    // =====================================================================
    public void FireMissile()
    {
        if (missilePrefab == null || launchPoint == null) return;

        Vector3 launchVelocity = CalculateLaunchVelocity();
        Vector3 spawnPos = loadedMissile != null ? loadedMissile.transform.position : launchPoint.position;

        GameObject missile = Instantiate(missilePrefab, spawnPos, Quaternion.LookRotation(launchVelocity));
        missile.name = "Missile_" + (ShotsFired + 1);
        missile.SetActive(true);

        if (loadedMissile != null) { Destroy(loadedMissile); loadedMissile = null; }
        reloadReadyTime = Time.time + Mathf.Max(0f, reloadDelay);

        missile.transform.localScale = missilePrefab.transform.localScale * missileVisualScale;

        var myColliders = GetComponentsInChildren<Collider>();
        foreach (var mc in missile.GetComponentsInChildren<Collider>())
            foreach (var bc in myColliders)
                Physics.IgnoreCollision(mc, bc, true);

        Rigidbody rb = missile.GetComponent<Rigidbody>();
        if (rb == null) rb = missile.AddComponent<Rigidbody>();
        rb.useGravity = true;
        rb.linearDamping = 0f;
        rb.angularDamping = 0f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = launchVelocity;

        if (missile.GetComponent<MissileNoseOrient>() == null)
            missile.AddComponent<MissileNoseOrient>();

        GameObject trail = null;
        if (inFlightTrailPrefab != null)
        {
            trail = Instantiate(inFlightTrailPrefab, missile.transform.position, missile.transform.rotation, missile.transform);
            trail.transform.localPosition = Vector3.zero;
            // Keep the trail's world size independent of the missile's scale.
            Vector3 ls = missile.transform.lossyScale;
            float es = EffectScale;
            trail.transform.localScale = new Vector3(es / Mathf.Max(ls.x, 1e-4f), es / Mathf.Max(ls.y, 1e-4f), es / Mathf.Max(ls.z, 1e-4f));
            ScaleParticleSizes(trail, trailParticleSizeMultiplier);
        }

        var shot = new ShotRecord
        {
            id = ShotsFired + 1,
            fireTime = Time.time,
            timeSincePrevShot = Time.time - lastShotTime,
            yaw = currentYaw,
            elevation = ElevationDeg,
            rangeSet = currentRange,
            apexSet = currentMaxHeight,
            launchSpeed = launchVelocity.magnitude,
            predictedTof = PredictedTOF,
            launchPos = spawnPos,
            predictedImpact = PredictedImpact,
            hasPrediction = HasPredictedImpact,
            tideSignal = DRSTi.TideAlarm.Instance != null ? DRSTi.TideAlarm.Instance.Current.ToString() : "",
            tideOffset = DRSTi.WaterSystem.Instance != null ? DRSTi.WaterSystem.Instance.TideOffset : 0f,
        };

        var impact = missile.AddComponent<MissileImpactExplosion>();
        impact.launcher = this;
        impact.shot = shot;
        impact.trail = trail;
        impact.mask = collisionMask;
        impact.explosionPrefab = explosionVFXPrefab;
        impact.explosionScale = ExplosionScaleValue;
        impact.explosionSound = useSyntheticExplosionSound ? ExplosionAudio.Clip : (explosionSFXClip != null ? explosionSFXClip : launchSFXClip);
        impact.delaySound = delaySoundBySpeedOfSound && positionalSound; // no 90 s delay when watching from the overview
        impact.soundVolume = impactVolume;
        impact.positional = positionalSound;

        if (launchVFXPrefab != null)
        {
            GameObject launchBurst = Instantiate(launchVFXPrefab, spawnPos, launchPoint.rotation);
            launchBurst.transform.localScale = Vector3.one * EffectScale;
            ScaleParticleSizes(launchBurst, launchParticleSizeMultiplier);
            Destroy(launchBurst, 3f);
        }

        if (launchSFXClip != null)
            ExplosionAudio.PlayAt(spawnPos, launchSFXClip, false, launchVolume, positionalSound);

        ShotsFired++;
        lastShotTime = Time.time;
        ActiveShot = shot;
        ActiveMissileBody = rb;
        if (scaleMarkersWithDistance)
        {
            MapSymbol.CreateBall(missile.transform, missilePinColor, pinSizePerMeter * 0.3f, "MissileMarker");
            MissileTag.Create(missile.transform, rb, shot, this);
        }

        MissileFired?.Invoke(shot);
    }

    /// <summary>Called by the missile when it hits the ground (or is lost).</summary>
    public void ReportImpact(ShotRecord shot, Vector3 pos, bool lost)
    {
        shot.impacted = !lost;
        shot.impactPos = pos;
        shot.impactTime = Time.time;
        shot.actualTof = Time.time - shot.fireTime;

        if (lost) shot.result = "LOST";
        else if (Range != null) Range.Score(shot);
        else shot.result = "IMPACT";

        LastShot = shot;
        if (ActiveShot == shot) ActiveMissileBody = null;
        MissileImpacted?.Invoke(shot);
    }

    // =====================================================================
    // Raycast helpers (ignore the launcher itself and missiles in flight)
    // =====================================================================
    public bool RaycastIgnoringLauncher(Vector3 origin, Vector3 dir, float dist, LayerMask mask, out RaycastHit best)
    {
        best = default;
        int n = Physics.RaycastNonAlloc(origin, dir, hitBuffer, dist, mask, QueryTriggerInteraction.Ignore);
        float bd = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            var h = hitBuffer[i];
            if (h.collider.transform.IsChildOf(transform)) continue;
            var arb = h.collider.attachedRigidbody;
            if (arb != null && arb.GetComponent<MissileImpactExplosion>() != null) continue;
            if (arb != null && arb.GetComponentInParent<XROrigin>() != null) continue;
            if (h.collider.GetComponentInParent<XROrigin>() != null) continue;
            if (h.distance < bd) { bd = h.distance; best = h; found = true; }
        }
        return found;
    }

    /// <summary>Ground height under a world XZ position.</summary>
    public bool GroundHeightAt(Vector3 p, out float y)
    {
        y = 0f;
        if (RaycastIgnoringLauncher(new Vector3(p.x, 20000f, p.z), Vector3.down, 40000f, terrainMask, out RaycastHit h))
        {
            y = h.point.y;
            return true;
        }
        return false;
    }

    // =====================================================================
    // Terrain snapping
    // =====================================================================
    [ContextMenu("Snap To Terrain")]
    public void SnapToTerrain()
    {
        if (!TryGetModelBounds(out Bounds b))
        {
            Debug.LogWarning("[VRMissileLauncher] SnapToTerrain: no MeshRenderer found on the battery.", this);
            return;
        }

        Physics.SyncTransforms();
        Vector3[] samples =
        {
            b.center,
            new Vector3(b.min.x, 0f, b.min.z), new Vector3(b.min.x, 0f, b.max.z),
            new Vector3(b.max.x, 0f, b.min.z), new Vector3(b.max.x, 0f, b.max.z),
        };

        bool found = false;
        float groundY = float.MinValue;
        foreach (var s in samples)
        {
            if (GroundHeightAt(s, out float y)) { found = true; groundY = Mathf.Max(groundY, y); }
        }

        if (!found)
        {
            Debug.LogWarning("[VRMissileLauncher] SnapToTerrain: no ground found below the battery. " +
                             "Make sure the terrain has a MeshCollider and is included in 'Terrain Mask'.", this);
            return;
        }

#if UNITY_EDITOR
        if (!Application.isPlaying)
            UnityEditor.Undo.RecordObject(transform, "Snap Missile Battery To Terrain");
#endif
        transform.position += Vector3.up * ((groundY + groundClearance) - b.min.y);
        Physics.SyncTransforms();
    }

    private bool TryGetModelBounds(out Bounds bounds)
    {
        bounds = default;
        bool has = false;
        foreach (var r in GetComponentsInChildren<Renderer>())
        {
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (r.gameObject.layer == MapSymbol.Layer) continue;
            if (loadedMissile != null && r.transform.IsChildOf(loadedMissile.transform)) continue;
            if (!has) { bounds = r.bounds; has = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return has;
    }

    // =====================================================================
    // Turret
    // =====================================================================
    private void UpdateTurretPivots()
    {
        Vector3 velocity = CalculateLaunchVelocity();
        if (velocity.sqrMagnitude < 0.001f) return;

        if (turretBasePivot != null)
        {
            Vector3 horizDir = new Vector3(velocity.x, 0f, velocity.z);
            if (horizDir != Vector3.zero)
                turretBasePivot.rotation = Quaternion.RotateTowards(turretBasePivot.rotation,
                    Quaternion.LookRotation(horizDir, Vector3.up), pivotTurnSpeed * Time.deltaTime);
        }
        if (launcherPitchPivot != null)
            launcherPitchPivot.rotation = Quaternion.RotateTowards(launcherPitchPivot.rotation,
                Quaternion.LookRotation(velocity, Vector3.up), pivotTurnSpeed * Time.deltaTime);
    }

    // =====================================================================
    // Loaded missile on the rail
    // =====================================================================
    private Quaternion RailRotation()
    {
        Quaternion aim = launcherPitchPivot != null ? launcherPitchPivot.rotation : launchPoint.rotation;
        return aim * Quaternion.Euler(loadedMissileRotationOffset);
    }

    private void PlaceLoadedMissile(Transform t)
    {
        t.SetPositionAndRotation(launchPoint.TransformPoint(loadedMissileOffset), RailRotation());
    }

    private void SpawnLoadedMissile()
    {
        if (missilePrefab == null || launchPoint == null) return;

        loadedMissile = Instantiate(missilePrefab);
        loadedMissile.name = "LoadedMissile";
        loadedMissile.SetActive(true);

        foreach (var c in loadedMissile.GetComponentsInChildren<Collider>(true)) { c.enabled = false; Destroy(c); }
        foreach (var rb in loadedMissile.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
        foreach (var mb in loadedMissile.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;

        loadedMissile.transform.localScale = sourceMissileWorldScale * loadedMissileScale;
        PlaceLoadedMissile(loadedMissile.transform);
        loadedMissile.transform.SetParent(launchPoint, true);
    }

    // =====================================================================
    // Particles
    // =====================================================================
    private static void ScaleParticleSizes(GameObject root, float multiplier)
    {
        if (root == null || Mathf.Approximately(multiplier, 1f)) return;
        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            if (main.startSize3D)
            {
                main.startSizeXMultiplier *= multiplier;
                main.startSizeYMultiplier *= multiplier;
                main.startSizeZMultiplier *= multiplier;
            }
            else main.startSizeMultiplier *= multiplier;

            var shape = ps.shape;
            if (shape.enabled) shape.radius *= Mathf.Sqrt(multiplier);
        }
    }

    // =====================================================================
    // Crosshair
    // =====================================================================
    private GameObject CreateCrosshair()
    {
        generatedCrosshair = true;
        var root = new GameObject("ImpactCrosshair");
        var mat = MatUtil.Make(crosshairColor, true);

        MakeCrosshairLine(root.transform, mat, "BarX", new[] { new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f) }, false);
        MakeCrosshairLine(root.transform, mat, "BarZ", new[] { new Vector3(0f, 0f, -0.5f), new Vector3(0f, 0f, 0.5f) }, false);

        const int seg = 32;
        var ring = new Vector3[seg];
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            ring[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.3f;
        }
        MakeCrosshairLine(root.transform, mat, "Ring", ring, true);

        root.layer = MapSymbol.Layer;
        foreach (Transform c in root.transform) c.gameObject.layer = MapSymbol.Layer;
        root.SetActive(false);
        return root;
    }

    private void MakeCrosshairLine(Transform parent, Material mat, string name, Vector3[] pts, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // child XY plane == parent XZ (ground) plane
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = loop;
        lr.widthMultiplier = crosshairLineWidth;
        lr.alignment = LineAlignment.TransformZ;
        lr.sharedMaterial = mat;
        lr.startColor = lr.endColor = crosshairColor;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        var local = new Vector3[pts.Length];
        for (int i = 0; i < pts.Length; i++) local[i] = new Vector3(pts[i].x, -pts[i].z, 0f);
        lr.positionCount = local.Length;
        lr.SetPositions(local);
    }

    // =====================================================================
    // Missile behaviours
    // =====================================================================
    public class MissileNoseOrient : MonoBehaviour
    {
        private Rigidbody rb;
        void Start() { rb = GetComponent<Rigidbody>(); }
        void FixedUpdate()
        {
            if (rb == null) return;
            Vector3 vel = rb.linearVelocity;
            if (vel.sqrMagnitude > 0.5f) rb.MoveRotation(Quaternion.LookRotation(vel));
        }
    }

    public class MissileImpactExplosion : MonoBehaviour
    {
        public VRMissileLauncher launcher;
        public ShotRecord shot;
        public GameObject trail;
        public LayerMask mask = ~0;
        public GameObject explosionPrefab;
        public float explosionScale = 10f;
        public AudioClip explosionSound;
        public bool delaySound = true;
        public float soundVolume = 2.5f;
        public bool positional = false;
        public float maxLifetime = 120f;

        private Rigidbody rb;
        private float spawnTime;
        private bool hasExploded = false;

        void Start()
        {
            rb = GetComponent<Rigidbody>();
            spawnTime = Time.time;
        }

        void FixedUpdate()
        {
            if (hasExploded || rb == null) return;

            // Sweep ahead along this physics step so fast missiles can't tunnel through the terrain
            // (the missile mesh usually has no collider of its own).
            Vector3 vel = rb.linearVelocity;
            float step = vel.magnitude * Time.fixedDeltaTime;
            if (step > 1e-3f && launcher != null &&
                launcher.RaycastIgnoringLauncher(rb.position, vel / vel.magnitude, step * 1.1f, mask, out RaycastHit hit))
            {
                Explode(hit.point, false, IsWater(hit.collider));
                return;
            }

            if (Time.time - spawnTime > maxLifetime || rb.position.y < -5000f)
                Explode(rb.position, true);
        }

        void OnCollisionEnter(Collision collision)
        {
            if (launcher != null && collision.collider.transform.IsChildOf(launcher.transform)) return;
            Explode(collision.contactCount > 0 ? collision.GetContact(0).point : transform.position, false, IsWater(collision.collider));
        }

        private static bool IsWater(Collider c)
        {
            var w = DRSTi.WaterSystem.Instance;
            return w != null && w.IsWaterCollider(c);
        }

        private void Explode(Vector3 hitPos, bool lost, bool hitWater = false)
        {
            if (hasExploded) return;
            hasExploded = true;

            // Sea impact: add a water plume (the normal explosion and sound still play).
            if (!lost && hitWater && DRSTi.WaterSystem.Instance != null)
                DRSTi.WaterSystem.Instance.SpawnSplash(hitPos, explosionScale);

            if (!lost)
            {
                if (explosionPrefab != null)
                {
                    GameObject exp = Instantiate(explosionPrefab, hitPos, Quaternion.identity);
                    foreach (var ps in exp.GetComponentsInChildren<ParticleSystem>(true))
                    {
                        var main = ps.main;
                        main.scalingMode = ParticleSystemScalingMode.Hierarchy; // whole effect scales together
                    }
                    foreach (var l in exp.GetComponentsInChildren<Light>(true)) l.range *= explosionScale;
                    exp.transform.localScale = Vector3.one * explosionScale;
                    Destroy(exp, 8f);
                }
                if (explosionSound != null)
                    ExplosionAudio.PlayAt(hitPos, explosionSound, delaySound, soundVolume, positional);
                if (launcher != null && launcher.scaleMarkersWithDistance)
                    MapSymbol.CreateFlash(hitPos, launcher.pinSizePerMeter * 0.8f);
            }

            // Let the smoke trail linger and fade instead of vanishing with the missile.
            if (trail != null)
            {
                trail.transform.SetParent(null, true);
                foreach (var ps in trail.GetComponentsInChildren<ParticleSystem>(true))
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                Destroy(trail, 8f);
            }

            if (launcher != null && shot != null)
                launcher.ReportImpact(shot, hitPos, lost);

            Destroy(gameObject);
        }
    }
}
