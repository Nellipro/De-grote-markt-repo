using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public class VRGodRayController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Material skyMaterial;
    [SerializeField] private Light directionalLight;
    [SerializeField] private Transform vrCamera;
    [SerializeField] private Mesh beamMesh;
    [SerializeField] private Material beamMaterial;

    [Header("Sky & Morning Schedule")]
    [SerializeField] private bool syncLightWithSkyShader = true;
    [Range(0f, 1f)] [SerializeField] private float morningStartTime = 0.23f;
    [Range(0f, 1f)] [SerializeField] private float morningEndTime = 0.45f;
    [Range(0.01f, 0.1f)] [SerializeField] private float morningFadeDuration = 0.04f;

    [Header("Placement Mode")]
    [SerializeField] private List<Transform> spawnAnchors = new List<Transform>();
    [SerializeField] private int fallbackBeamCount = 10;
    [SerializeField] private Vector2 spawnAreaXZ = new Vector2(20f, 20f);
    [SerializeField] private float spawnHeightOffset = 8f;

    [Header("Wall & Surface Occlusion")]
    [SerializeField] private LayerMask obstacleMask = ~0;
    [SerializeField] private float surfacePenetrationOffset = 0.15f;
    [SerializeField] private float raycastAngleThreshold = 0.25f;

    [Header("Beam Shape & Variation")]
    [SerializeField] private Vector2 widthRange = new Vector2(1.2f, 2.8f);
    [SerializeField] private Vector2 maxLengthRange = new Vector2(10f, 18f);
    [SerializeField] private float maxAngleSpread = 2.5f;

    [Header("VR Comfort & Atmosphere")]
    [SerializeField] private float nearFadeRadius = 2.2f;
    [SerializeField] private float maxAlpha = 0.075f;
    [SerializeField] private float shimmerSpeed = 0.5f;
    [SerializeField] private float shimmerAmount = 0.18f;

    private readonly List<Transform> _beams = new List<Transform>();
    private readonly List<MaterialPropertyBlock> _propBlocks = new List<MaterialPropertyBlock>();
    private readonly List<MeshRenderer> _renderers = new List<MeshRenderer>();
    private readonly List<float> _baseWidths = new List<float>();
    private readonly List<float> _maxBeamLengths = new List<float>();
    private readonly List<float> _activeBeamLengths = new List<float>();
    private readonly List<float> _phaseOffsets = new List<float>();
    private readonly List<Quaternion> _spreadOffsets = new List<Quaternion>();

    private bool _beamsVisible;
    private Quaternion _lastRaycastLightRotation = Quaternion.identity;
    private bool _forceOcclusionUpdate = true;

    private static readonly int BaseColorID = Shader.PropertyToID("_BaseColor");
    private static readonly int TimeOfDayID = Shader.PropertyToID("_TimeOfDay");
    private static readonly int SunOrbitYawID = Shader.PropertyToID("_SunOrbitYaw");
    private static readonly int DaySunColorID = Shader.PropertyToID("_SunColor");
    private static readonly int TwilightSunColorID = Shader.PropertyToID("_TwilightSunColor");

    protected virtual void Start()
    {
        if (vrCamera == null && Camera.main != null)
        {
            vrCamera = Camera.main.transform;
        }

        if (beamMaterial != null)
        {
            beamMaterial.enableInstancing = true;
        }

        SpawnBeams();
        SetBeamsActive(false);
    }

    protected virtual void Update()
    {
        float timeOfDay = GetCurrentTimeOfDay();
        float morningFactor = CalculateMorningFactor(timeOfDay);

        if (syncLightWithSkyShader && skyMaterial != null && directionalLight != null)
        {
            SyncDirectionalLightWithSky(timeOfDay);
        }

        bool shouldBeVisible = morningFactor > 0.001f;
        if (shouldBeVisible != _beamsVisible)
        {
            SetBeamsActive(shouldBeVisible);
            if (shouldBeVisible)
            {
                _forceOcclusionUpdate = true;
            }
        }

        if (!_beamsVisible)
        {
            return;
        }

        AlignBeamsToLight();

        if (directionalLight != null)
        {
            float angleDelta = Quaternion.Angle(_lastRaycastLightRotation, directionalLight.transform.rotation);
            if (_forceOcclusionUpdate || angleDelta >= raycastAngleThreshold)
            {
                UpdateBeamOcclusion();
                _lastRaycastLightRotation = directionalLight.transform.rotation;
                _forceOcclusionUpdate = false;
            }
        }

        UpdateVRCameraFade(morningFactor, timeOfDay);
    }

    protected virtual void SpawnBeams()
    {
        bool useAnchors = spawnAnchors != null && spawnAnchors.Count > 0;
        int count = useAnchors ? spawnAnchors.Count : fallbackBeamCount;

        for (int i = 0; i < count; i++)
        {
            GameObject beamObj = new GameObject($"GodRay_Beam_{i}");

            if (useAnchors && spawnAnchors[i] != null)
            {
                beamObj.transform.SetParent(spawnAnchors[i], false);
                beamObj.transform.localPosition = Vector3.zero;
            }
            else
            {
                beamObj.transform.SetParent(transform, false);
                beamObj.transform.localPosition = new Vector3(
                    Random.Range(-spawnAreaXZ.x * 0.5f, spawnAreaXZ.x * 0.5f),
                    spawnHeightOffset,
                    Random.Range(-spawnAreaXZ.y * 0.5f, spawnAreaXZ.y * 0.5f)
                );
            }

            float width = Random.Range(widthRange.x, widthRange.y);
            float maxLength = Random.Range(maxLengthRange.x, maxLengthRange.y);
            beamObj.transform.localScale = new Vector3(width, maxLength, width);

            MeshFilter filter = beamObj.AddComponent<MeshFilter>();
            filter.sharedMesh = beamMesh;

            MeshRenderer renderer = beamObj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = beamMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            _beams.Add(beamObj.transform);
            _renderers.Add(renderer);
            _propBlocks.Add(new MaterialPropertyBlock());
            _baseWidths.Add(width);
            _maxBeamLengths.Add(maxLength);
            _activeBeamLengths.Add(maxLength);
            _phaseOffsets.Add(Random.Range(0f, Mathf.PI * 2f));
            _spreadOffsets.Add(Quaternion.Euler(
                Random.Range(-maxAngleSpread, maxAngleSpread),
                Random.Range(0f, 360f),
                Random.Range(-maxAngleSpread, maxAngleSpread)
            ));
        }
    }

    protected virtual float GetCurrentTimeOfDay()
    {
        if (skyMaterial != null && skyMaterial.HasProperty(TimeOfDayID))
        {
            return Mathf.Repeat(skyMaterial.GetFloat(TimeOfDayID), 1f);
        }

        return 0.30f;
    }

    protected virtual float CalculateMorningFactor(float timeOfDay)
    {
        float fadeIn = Mathf.SmoothStep(morningStartTime, morningStartTime + morningFadeDuration, timeOfDay);
        float fadeOut = 1f - Mathf.SmoothStep(morningEndTime - morningFadeDuration, morningEndTime, timeOfDay);
        return Mathf.Clamp01(fadeIn * fadeOut);
    }

    protected virtual void SyncDirectionalLightWithSky(float timeOfDay)
    {
        float yawDegrees = skyMaterial.HasProperty(SunOrbitYawID) ? skyMaterial.GetFloat(SunOrbitYawID) : 170f;
        float pitchRad = Mathf.Deg2Rad * ((timeOfDay * 360f) - 90f);
        float yawRad = Mathf.Deg2Rad * yawDegrees;

        float cosPitch = Mathf.Cos(pitchRad);
        Vector3 sunDirection = new Vector3(
            -cosPitch * Mathf.Sin(yawRad),
            Mathf.Sin(pitchRad),
            -cosPitch * Mathf.Cos(yawRad)
        ).normalized;

        if (sunDirection.sqrMagnitude > 0.0001f)
        {
            directionalLight.transform.rotation = Quaternion.LookRotation(-sunDirection, Vector3.up);
        }
    }

    protected virtual void AlignBeamsToLight()
    {
        if (directionalLight == null) return;

        Quaternion baseLightRotation = Quaternion.FromToRotation(Vector3.down, directionalLight.transform.forward);

        for (int i = 0; i < _beams.Count; i++)
        {
            _beams[i].rotation = baseLightRotation * _spreadOffsets[i];
        }
    }

    protected virtual void UpdateBeamOcclusion()
    {
        for (int i = 0; i < _beams.Count; i++)
        {
            Transform beam = _beams[i];
            Vector3 rayOrigin = beam.position;
            Vector3 rayDirection = -beam.up;
            float maxDist = _maxBeamLengths[i];

            float clampedLength = maxDist;
            if (Physics.Raycast(rayOrigin, rayDirection, out RaycastHit hit, maxDist, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                clampedLength = Mathf.Max(0.05f, hit.distance + surfacePenetrationOffset);
            }

            _activeBeamLengths[i] = clampedLength;
            beam.localScale = new Vector3(_baseWidths[i], clampedLength, _baseWidths[i]);
        }
    }

    protected virtual void UpdateVRCameraFade(float morningFactor, float timeOfDay)
    {
        if (vrCamera == null) return;

        Color activeSunColor = GetActiveMorningColor(timeOfDay);
        float time = Time.time * shimmerSpeed;

        for (int i = 0; i < _beams.Count; i++)
        {
            Transform beam = _beams[i];
            float currentLength = _activeBeamLengths[i];

            if (currentLength <= 0.1f)
            {
                _renderers[i].enabled = false;
                continue;
            }

            if (!_renderers[i].enabled)
            {
                _renderers[i].enabled = true;
            }

            Vector3 start = beam.position;
            Vector3 end = start + (-beam.up * currentLength);

            float distToAxis = DistancePointToSegment(vrCamera.position, start, end);
            float proximityFade = Mathf.Clamp01((distToAxis - 0.35f) / nearFadeRadius);
            float shimmer = 1f - shimmerAmount + (Mathf.Sin(time + _phaseOffsets[i]) * 0.5f + 0.5f) * shimmerAmount;

            Color finalColor = activeSunColor;
            finalColor.a = maxAlpha * morningFactor * proximityFade * shimmer;

            _propBlocks[i].SetColor(BaseColorID, finalColor);
            _renderers[i].SetPropertyBlock(_propBlocks[i]);
        }
    }

    protected virtual Color GetActiveMorningColor(float timeOfDay)
    {
        if (skyMaterial != null && skyMaterial.HasProperty(DaySunColorID) && skyMaterial.HasProperty(TwilightSunColorID))
        {
            float pitchRad = Mathf.Deg2Rad * ((timeOfDay * 360f) - 90f);
            float sunHeight = Mathf.Sin(pitchRad);
            float twilightBlend = Mathf.SmoothStep(-0.15f, 0.0f, sunHeight) * (1f - Mathf.SmoothStep(0.0f, 0.20f, sunHeight));

            Color dayCol = skyMaterial.GetColor(DaySunColorID);
            Color twilightCol = skyMaterial.GetColor(TwilightSunColorID);
            Color blended = Color.Lerp(dayCol, twilightCol, twilightBlend);

            float maxChannel = Mathf.Max(blended.r, Mathf.Max(blended.g, blended.b));
            if (maxChannel > 1f)
            {
                blended /= maxChannel;
            }
            return blended;
        }

        return directionalLight != null ? directionalLight.color : Color.white;
    }

    protected virtual void SetBeamsActive(bool active)
    {
        _beamsVisible = active;
        for (int i = 0; i < _renderers.Count; i++)
        {
            if (_renderers[i] != null)
            {
                _renderers[i].enabled = active;
            }
        }
    }

    private static float DistancePointToSegment(Vector3 point, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float lengthSq = ab.sqrMagnitude;
        if (lengthSq < 0.0001f) return Vector3.Distance(point, a);

        float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / lengthSq);
        Vector3 closestPoint = a + t * ab;
        return Vector3.Distance(point, closestPoint);
    }
}