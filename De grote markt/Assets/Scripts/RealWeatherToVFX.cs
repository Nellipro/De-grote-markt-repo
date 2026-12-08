using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.VFX;

public class RealWeatherToVFX : MonoBehaviour
{
    [Header("Xweather Credentials")]
    [SerializeField] private string clientId = "";
    [SerializeField] private string clientSecret = "";

    [Header("Weather VFX Objects")]
    [SerializeField] private VisualEffect snowVFX;      // VfxSneeuw
    [SerializeField] private VisualEffect lightningVFX; // VfxLighning
    [SerializeField] private VisualEffect rainVFX;      // VfxRegen
    [SerializeField] private VisualEffect hailVFX;      // VfxHagel
    [SerializeField] private VisualEffect hail2VFX;     // VfxHagel_2

    [Header("Sun / Lighting")]
    [SerializeField] private Light directionalLight;
    [Tooltip("Updates the Directional Light rotation using current time and location")]
    [SerializeField] private bool updateSunRotation = true;
    [Tooltip("Minimum angle change (in degrees) required before updating target sun rotation")]
    [SerializeField] private float minSunAngleChangeDeg = 0.05f;
    [Tooltip("Optional minimum pitch angle when sun is below horizon (e.g. -10 for night)")]
    [SerializeField] private float nightLightPitch = -10f;
    [Tooltip("Smoothly interpolate light rotation instead of snapping (0 = snap immediately)")]
    [SerializeField] private float sunRotationSmoothSpeed = 5f;

    [Header("Material Time Of Day")]
    [SerializeField] private Material targetMaterial;
    [SerializeField] private string timeOfDayProperty = "_TimeOfDay";
    [SerializeField] private bool updateMaterialTimeOfDay = true;

    [Header("Optional VFX Property Names")]
    [SerializeField] private string rainAmountProperty = "RainAmount 2";
    [SerializeField] private string snowAmountProperty = "SnowAmount";
    [SerializeField] private string windXPropertyName = "WindX";
    [SerializeField] private string windZPropertyName = "WindZ";

    [Header("Location & Polling")]
    [SerializeField] private double latitude = 52.5167;
    [SerializeField] private double longitude = 6.0833;
    [Tooltip("How often to refresh weather data in seconds (minimum 60s)")]
    [SerializeField] private float refreshIntervalSeconds = 600f;

    [Header("Intensity Multipliers")]
    [SerializeField] private float rainSpawnMultiplier = 500f;
    [SerializeField] private float snowSpawnMultiplier = 500f;
    [SerializeField] private uint activeHailSpawnRate = 400;
    [SerializeField] private float windStrengthScale = 1.0f;

    [Header("Test Override (Ignores Live API)")]
    [SerializeField] private bool overrideWeather = false;
    [SerializeField] private bool testSnow = false;
    [SerializeField] private bool testRain = true;
    [SerializeField] private bool testLightning = false;
    [SerializeField] private bool testHail = false;
    [SerializeField] private float testRainMM = 2.5f;
    [SerializeField] private float testSnowCM = 1.5f;
    [SerializeField] private float testWindSpeedKPH = 25f;
    [SerializeField] private float testWindDirDEG = 90f;
    [SerializeField] private bool overrideTimeOfDay = false;
    [Range(0f, 24f)]
    [SerializeField] private float testHourOfDay = 14f;

    [Header("Debugging")]
    [SerializeField] private bool enableDebugLogs = true;
    [SerializeField] private bool logRawJson = false;

    private Quaternion targetSunRotation;
    private bool hasTargetSunRotation;
    private bool hasAppliedSunAngle;
    private float lastAppliedPitch;
    private float lastAppliedYaw;

    private void Awake()
    {
        if (directionalLight == null)
        {
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.type == LightType.Directional)
                {
                    directionalLight = l;
                    break;
                }
            }
        }
    }

    private void LogInfo(string message)
    {
        if (enableDebugLogs)
        {
            Debug.Log($"[RealWeatherToVFX] {message}", this);
        }
    }

    private void LogWarn(string message)
    {
        if (enableDebugLogs)
        {
            Debug.LogWarning($"[RealWeatherToVFX] {message}", this);
        }
    }

    private void OnEnable()
    {
        hasAppliedSunAngle = false;
        UpdateSunDirection(snapImmediate: true);

        if (overrideWeather)
        {
            LogInfo("Override Weather is ENABLED on enable. Applying test values immediately.");
            ApplyOverrideWeather();
        }

        LogInfo($"Starting weather poll loop every {Mathf.Max(60f, refreshIntervalSeconds)}s for ({latitude}, {longitude}).");
        StartCoroutine(WeatherPollLoop());
    }

    private void OnDisable()
    {
        LogInfo("Weather poll loop stopped (component disabled).");
    }

    private void Update()
    {
        if (!updateSunRotation || directionalLight == null || !hasTargetSunRotation)
        {
            return;
        }

        if (sunRotationSmoothSpeed <= 0f || Quaternion.Angle(directionalLight.transform.rotation, targetSunRotation) < 0.01f)
        {
            directionalLight.transform.rotation = targetSunRotation;
        }
        else
        {
            directionalLight.transform.rotation = Quaternion.Slerp(
                directionalLight.transform.rotation,
                targetSunRotation,
                Time.deltaTime * sunRotationSmoothSpeed
            );
        }
    }

    private void OnValidate()
    {
        minSunAngleChangeDeg = Mathf.Max(0.001f, minSunAngleChangeDeg);

        if (Application.isPlaying)
        {
            hasAppliedSunAngle = false;
            UpdateSunDirection(snapImmediate: true);
            if (overrideWeather)
            {
                ApplyOverrideWeather();
            }
        }
    }

    [ContextMenu("Apply Test Override Now")]
    public void ApplyOverrideWeather()
    {
        hasAppliedSunAngle = false;
        UpdateSunDirection(snapImmediate: true);

        string code =
            (testLightning ? "T" : "") +
            (testHail ? "H" : "") +
            (testSnow ? "S" : "") +
            (testRain ? "R" : "");

        float effectiveRainMM = testRain ? Mathf.Max(0.1f, testRainMM) : 0f;
        float effectiveSnowCM = testSnow ? Mathf.Max(0.1f, testSnowCM) : 0f;

        LogInfo($"Applying TEST OVERRIDE -> code='{code}', rainMM={effectiveRainMM}, snowCM={effectiveSnowCM}, windKPH={testWindSpeedKPH}, windDir={testWindDirDEG}");

        ApplyWeatherValues(
            sourceLabel: "TEST OVERRIDE",
            weatherCoded: code,
            weatherText: "manual test override",
            precipMM: effectiveRainMM,
            snowCM: effectiveSnowCM,
            windSpeedKPH: testWindSpeedKPH,
            windDirDEG: testWindDirDEG
        );
    }

    private IEnumerator WeatherPollLoop()
    {
        while (true)
        {
            UpdateSunDirection(snapImmediate: false);

            if (overrideWeather)
            {
                LogInfo("Override Weather is active; skipping live Xweather fetch and applying test values.");
                ApplyOverrideWeather();
            }
            else
            {
                yield return StartCoroutine(FetchAndApplyWeather());
            }

            float waitTime = Mathf.Max(60f, refreshIntervalSeconds);
            LogInfo($"Waiting {waitTime}s before next weather check...");
            yield return new WaitForSeconds(waitTime);
        }
    }

    public IEnumerator FetchAndApplyWeather()
    {
        if (overrideWeather)
        {
            ApplyOverrideWeather();
            yield break;
        }

        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            LogWarn("Client ID or Client Secret is empty. Assign both in the Inspector.");
            yield break;
        }

        string latStr = latitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string lonStr = longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string idEscaped = UnityWebRequest.EscapeURL(clientId.Trim());
        string secretEscaped = UnityWebRequest.EscapeURL(clientSecret.Trim());

        string url =
            $"https://data.api.xweather.com/conditions/{latStr},{lonStr}" +
            $"?client_id={idEscaped}&client_secret={secretEscaped}";

        string safeLogUrl =
            $"https://data.api.xweather.com/conditions/{latStr},{lonStr}" +
            $"?client_id={idEscaped}&client_secret=***";
        LogInfo($"Requesting Xweather data: {safeLogUrl}");

        using (UnityWebRequest request = UnityWebRequest.Get(url))
        {
            yield return request.SendWebRequest();

            LogInfo($"HTTP finished -> Result: {request.result}, Code: {request.responseCode}");

            if (request.result != UnityWebRequest.Result.Success)
            {
                LogWarn($"Request failed ({request.responseCode}): {request.error} | Body: {request.downloadHandler.text}");
                yield break;
            }

            string json = request.downloadHandler.text;
            if (logRawJson)
            {
                LogInfo($"Raw JSON: {json}");
            }

            XweatherResponse response = null;
            try
            {
                response = JsonUtility.FromJson<XweatherResponse>(json);
            }
            catch (Exception ex)
            {
                LogWarn($"JSON parse exception: {ex.Message}");
                yield break;
            }

            if (response == null || !response.success || response.response == null || response.response.Length == 0)
            {
                LogWarn($"Invalid or unsuccessful Xweather payload: {json}");
                yield break;
            }

            LogInfo($"Parsed Xweather response successfully (entries: {response.response.Length}).");
            ApplyWeather(response.response[0]);
        }
    }

    private void UpdateSunDirection(bool snapImmediate)
    {
        DateTime utcNow = DateTime.UtcNow;
        double localOffsetHours = longitude / 15.0;

        double hoursForShader;
        if (overrideWeather && overrideTimeOfDay)
        {
            hoursForShader = testHourOfDay;
            double utcHour = testHourOfDay - localOffsetHours;
            utcNow = DateTime.UtcNow.Date.AddHours(utcHour);
        }
        else
        {
            DateTime approxLocal = utcNow.AddHours(localOffsetHours);
            hoursForShader = approxLocal.Hour + approxLocal.Minute / 60.0 + approxLocal.Second / 3600.0;
        }

        UpdateMaterialTimeOfDay(hoursForShader);

        if (!updateSunRotation)
        {
            return;
        }

        if (directionalLight == null)
        {
            LogWarn("Directional Light slot is not assigned.");
            return;
        }

        CalculateSunAngles(latitude, longitude, utcNow, out float elevationDeg, out float azimuthDeg);

        float pitch = elevationDeg >= 0f ? elevationDeg : nightLightPitch;
        float yaw = Mathf.Repeat(azimuthDeg + 180f, 360f);

        float pitchDelta = Mathf.Abs(Mathf.DeltaAngle(lastAppliedPitch, pitch));
        float yawDelta = Mathf.Abs(Mathf.DeltaAngle(lastAppliedYaw, yaw));

        if (hasAppliedSunAngle && pitchDelta < minSunAngleChangeDeg && yawDelta < minSunAngleChangeDeg)
        {
            if (snapImmediate && hasTargetSunRotation)
            {
                directionalLight.transform.rotation = targetSunRotation;
            }
            return;
        }

        lastAppliedPitch = pitch;
        lastAppliedYaw = yaw;
        hasAppliedSunAngle = true;

        targetSunRotation = Quaternion.Euler(pitch, yaw, 0f);
        hasTargetSunRotation = true;

        if (snapImmediate)
        {
            directionalLight.transform.rotation = targetSunRotation;
        }

        LogInfo($"Sun position -> Elevation: {elevationDeg:F1} deg, Azimuth: {azimuthDeg:F1} deg | Light Euler: ({pitch:F1}, {yaw:F1}, 0.0)");
    }

    private void UpdateMaterialTimeOfDay(double hours24)
    {
        if (!updateMaterialTimeOfDay)
        {
            return;
        }

        if (targetMaterial == null)
        {
            LogWarn("Target Material slot is not assigned for _TimeOfDay.");
            return;
        }

        if (string.IsNullOrEmpty(timeOfDayProperty))
        {
            LogWarn("Time Of Day property name is empty.");
            return;
        }

        if (!targetMaterial.HasFloat(timeOfDayProperty))
        {
            LogWarn($"Material '{targetMaterial.name}' has no float property named '{timeOfDayProperty}'.");
            return;
        }

        // Map 0..24h -> 0..1 (0 = 12:00 AM, 0.5 = 12:00 PM, ~0.9993 = 11:59 PM)
        double wrappedHours = ((hours24 % 24.0) + 24.0) % 24.0;
        float normalizedTime = Mathf.Clamp01((float)(wrappedHours / 24.0));

        targetMaterial.SetFloat(timeOfDayProperty, normalizedTime);
        LogInfo($"Material '{targetMaterial.name}' set float '{timeOfDayProperty}' = {normalizedTime:F4} (from {wrappedHours:F2}h)");
    }

    private static void CalculateSunAngles(double latDeg, double lonDeg, DateTime utcTime, out float elevationDeg, out float azimuthDeg)
    {
        int dayOfYear = utcTime.DayOfYear;
        double utcHours = utcTime.Hour + utcTime.Minute / 60.0 + utcTime.Second / 3600.0;

        double gamma = (2.0 * Math.PI / 365.0) * (dayOfYear - 1 + (utcHours - 12.0) / 24.0);

        double eqTime = 229.18 * (
            0.000075 +
            0.001868 * Math.Cos(gamma) -
            0.032077 * Math.Sin(gamma) -
            0.014615 * Math.Cos(2.0 * gamma) -
            0.040849 * Math.Sin(2.0 * gamma)
        );

        double decl =
            0.006918 -
            0.399912 * Math.Cos(gamma) +
            0.070257 * Math.Sin(gamma) -
            0.006758 * Math.Cos(2.0 * gamma) +
            0.000907 * Math.Sin(2.0 * gamma) -
            0.002697 * Math.Cos(3.0 * gamma) +
            0.00148 * Math.Sin(3.0 * gamma);

        double timeOffset = eqTime + 4.0 * lonDeg;
        double tst = (utcHours * 60.0 + timeOffset) % 1440.0;
        if (tst < 0.0)
        {
            tst += 1440.0;
        }

        double haDeg = tst / 4.0 < 0.0 ? tst / 4.0 + 180.0 : tst / 4.0 - 180.0;
        double haRad = haDeg * Math.PI / 180.0;
        double latRad = latDeg * Math.PI / 180.0;

        double cosZenith =
            Math.Sin(latRad) * Math.Sin(decl) +
            Math.Cos(latRad) * Math.Cos(decl) * Math.Cos(haRad);
        cosZenith = Math.Max(-1.0, Math.Min(1.0, cosZenith));

        double zenithRad = Math.Acos(cosZenith);
        elevationDeg = (float)(90.0 - zenithRad * 180.0 / Math.PI);

        double sinZenith = Math.Sin(zenithRad);
        double azRad = 0.0;
        if (Math.Abs(sinZenith) > 1e-6)
        {
            double cosAz = (Math.Sin(latRad) * cosZenith - Math.Sin(decl)) / (Math.Cos(latRad) * sinZenith);
            cosAz = Math.Max(-1.0, Math.Min(1.0, cosAz));
            azRad = Math.Acos(cosAz);
            if (haDeg > 0.0)
            {
                azRad = 2.0 * Math.PI - azRad;
            }
        }

        azimuthDeg = (float)(azRad * 180.0 / Math.PI);
    }

    private void ApplyWeather(ConditionEntry entry)
    {
        PeriodsData p = entry.periods != null && entry.periods.Length > 0 ? entry.periods[0] : null;
        if (p == null)
        {
            LogWarn("First condition entry has no 'periods' data.");
            return;
        }

        LogInfo(
            $"Raw period values -> weatherCoded='{p.weatherCoded}', weather='{p.weather}', " +
            $"precipMM={p.precipMM}, snowCM={p.snowCM}, windSpeedKPH={p.windSpeedKPH}, windDirDEG={p.windDirDEG}"
        );

        ApplyWeatherValues(
            sourceLabel: "XWEATHER LIVE",
            weatherCoded: p.weatherCoded,
            weatherText: p.weather,
            precipMM: p.precipMM,
            snowCM: p.snowCM,
            windSpeedKPH: p.windSpeedKPH,
            windDirDEG: p.windDirDEG
        );
    }

    private void ApplyWeatherValues(
        string sourceLabel,
        string weatherCoded,
        string weatherText,
        float precipMM,
        float snowCM,
        float windSpeedKPH,
        float windDirDEG)
    {
        string code = (weatherCoded ?? string.Empty).ToUpperInvariant();
        string text = (weatherText ?? string.Empty).ToLowerInvariant();

        bool hasLightning = code.Contains("T") || text.Contains("thunder") || text.Contains("lightning");
        bool hasHail = code.Contains("H") || text.Contains("hail");
        bool hasSnow = snowCM > 0.01f || code.Contains("S") || code.Contains("SNOW") || text.Contains("snow");
        bool hasRain = precipMM > 0.01f || code.Contains("R") || code.Contains("RAIN") || code.Contains("SHOWER") || text.Contains("rain");

        LogInfo($"[{sourceLabel}] Detected states -> Snow: {hasSnow}, Lightning: {hasLightning}, Rain: {hasRain}, Hail: {hasHail}");

        SetVFXActive("Snow", snowVFX, hasSnow);
        SetVFXActive("Lightning", lightningVFX, hasLightning);
        SetVFXActive("Rain", rainVFX, hasRain);
        SetVFXActive("Hail", hailVFX, hasHail);
        SetVFXActive("Hail 2", hail2VFX, hasHail);

        // windSpeedKPH -> m/s (divide by 3.6) and windDirDEG -> X and Z world axes
        float windSpeedMs = windSpeedKPH / 3.6f;
        float rad = windDirDEG * Mathf.Deg2Rad;
        float windX = Mathf.Sin(rad) * windSpeedMs * windStrengthScale;
        float windZ = Mathf.Cos(rad) * windSpeedMs * windStrengthScale;

        uint rainRate = hasRain ? (uint)Mathf.Max(50f, precipMM * rainSpawnMultiplier) : 0u;
        uint snowRate = hasSnow ? (uint)Mathf.Max(50f, snowCM * snowSpawnMultiplier) : 0u;
        uint hailRate = hasHail ? activeHailSpawnRate : 0u;

        LogInfo($"[{sourceLabel}] Computed rates & wind -> RainRate={rainRate}, SnowRate={snowRate}, HailRate={hailRate}, WindX={windX:F2}, WindZ={windZ:F2}");

        ApplySpawnRate("Rain", rainVFX, rainAmountProperty, rainRate);
        ApplySpawnRate("Snow", snowVFX, snowAmountProperty, snowRate);
        ApplySpawnRate("Hail", hailVFX, rainAmountProperty, hailRate);
        ApplySpawnRate("Hail 2", hail2VFX, rainAmountProperty, hailRate);

        ApplyWindAxes("Snow", snowVFX, windX, windZ);
        ApplyWindAxes("Rain", rainVFX, windX, windZ);
        ApplyWindAxes("Hail", hailVFX, windX, windZ);
        ApplyWindAxes("Hail 2", hail2VFX, windX, windZ);
    }

    private void SetVFXActive(string label, VisualEffect vfx, bool active)
    {
        if (vfx == null)
        {
            LogWarn($"{label} VFX slot is not assigned.");
            return;
        }

        if (vfx.gameObject.activeSelf != active)
        {
            vfx.gameObject.SetActive(active);
            LogInfo($"{label} ('{vfx.gameObject.name}') active set to {active}.");
        }
        else
        {
            LogInfo($"{label} ('{vfx.gameObject.name}') already active={active}.");
        }
    }

    private void ApplySpawnRate(string label, VisualEffect vfx, string propertyName, uint value)
    {
        if (vfx == null || string.IsNullOrEmpty(propertyName))
        {
            return;
        }

        if (vfx.HasUInt(propertyName))
        {
            vfx.SetUInt(propertyName, value);
            LogInfo($"{label} ('{vfx.gameObject.name}') set uint '{propertyName}' = {value}");
        }
        else if (vfx.HasFloat(propertyName))
        {
            vfx.SetFloat(propertyName, value);
            LogInfo($"{label} ('{vfx.gameObject.name}') set float '{propertyName}' = {value}");
        }
        else
        {
            LogWarn($"{label} ('{vfx.gameObject.name}') has no uint/float property named '{propertyName}'.");
        }
    }

    private void ApplyWindAxes(string label, VisualEffect vfx, float windX, float windZ)
    {
        if (vfx == null)
        {
            return;
        }

        SetFloatOrInt(label, vfx, windXPropertyName, windX);
        SetFloatOrInt(label, vfx, windZPropertyName, windZ);
    }

    private void SetFloatOrInt(string label, VisualEffect vfx, string propertyName, float value)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return;
        }

        if (vfx.HasFloat(propertyName))
        {
            vfx.SetFloat(propertyName, value);
            LogInfo($"{label} ('{vfx.gameObject.name}') set float '{propertyName}' = {value:F2}");
        }
        else if (vfx.HasInt(propertyName))
        {
            int intVal = Mathf.RoundToInt(value);
            vfx.SetInt(propertyName, intVal);
            LogInfo($"{label} ('{vfx.gameObject.name}') set int '{propertyName}' = {intVal}");
        }
        else if (vfx.HasUInt(propertyName))
        {
            uint uintVal = (uint)Mathf.Max(0, Mathf.RoundToInt(value));
            vfx.SetUInt(propertyName, uintVal);
            LogInfo($"{label} ('{vfx.gameObject.name}') set uint '{propertyName}' = {uintVal}");
        }
        else
        {
            LogWarn($"{label} ('{vfx.gameObject.name}') has no numeric property named '{propertyName}'.");
        }
    }

    [Serializable]
    private class XweatherResponse
    {
        public bool success;
        public ConditionEntry[] response;
    }

    [Serializable]
    private class ConditionEntry
    {
        public PeriodsData[] periods;
    }

    [Serializable]
    private class PeriodsData
    {
        public string weather;
        public string weatherCoded;
        public float precipMM;
        public float snowCM;
        public float windSpeedKPH;
        public float windDirDEG;
    }
}