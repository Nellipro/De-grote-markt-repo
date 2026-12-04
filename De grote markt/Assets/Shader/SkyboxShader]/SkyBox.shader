Shader "Custom/SkySphereWithSun"
{
    Properties
    {
        [Header(Cycle Controls)]
        _TimeOfDay ("Time Of Day", Range(0.0, 1.0)) = 0.42
        _SunOrbitYaw ("Sun Orbit Yaw", Range(0.0, 360.0)) = 170.0
        _HorizonExponent ("Horizon Sharpness", Range(0.1, 2.0)) = 0.65

        [Header(Day Sky Colors)]
        _DayZenithColor ("Day Zenith Color", Color) = (0.12, 0.40, 0.85, 1)
        _DayHorizonColor ("Day Horizon Color", Color) = (0.56, 0.80, 0.98, 1)
        _DayGroundColor ("Day Ground Color", Color) = (0.18, 0.22, 0.28, 1)

        [Header(Twilight Orange Colors)]
        _TwilightZenithColor ("Twilight Zenith Color", Color) = (0.36, 0.22, 0.34, 1)
        _TwilightHorizonColor ("Twilight Horizon Color", Color) = (1.00, 0.44, 0.14, 1)

        [Header(Night Sky Colors)]
        _NightZenithColor ("Night Zenith Color", Color) = (0.01, 0.02, 0.06, 1)
        _NightHorizonColor ("Night Horizon Color", Color) = (0.03, 0.05, 0.12, 1)
        _NightGroundColor ("Night Ground Color", Color) = (0.01, 0.01, 0.02, 1)

        [Header(Sun Settings)]
        [HDR] _SunColor ("Day Sun Color", Color) = (2.0, 1.8, 1.3, 1)
        [HDR] _TwilightSunColor ("Twilight Sun Color", Color) = (2.2, 0.85, 0.30, 1)
        _SunSize ("Sun Disc Radius", Range(0.01, 0.25)) = 0.06
        _SunHaloIntensity ("Sun Halo Intensity", Range(0.0, 5.0)) = 1.5
        _SunHaloSharpness ("Sun Halo Sharpness", Range(4.0, 128.0)) = 24.0

        [Header(Night Stars Rotation)]
        _StarIntensity ("Star Intensity", Range(0.0, 3.0)) = 1.4
    }

    SubShader
    {
        Tags 
        { 
            "Queue" = "Background" 
            "RenderType" = "Opaque" 
            "RenderPipeline" = "UniversalPipeline"
            "PreviewType" = "Skybox"
        }

        Cull Back
        ZWrite Off

        Pass
        {
            Name "SkySpherePass"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 directionWS : TEXCOORD0;
            };

            CBUFFER_START(UnityPerMaterial)
                float _TimeOfDay;
                float _SunOrbitYaw;
                float _HorizonExponent;

                float4 _DayZenithColor;
                float4 _DayHorizonColor;
                float4 _DayGroundColor;

                float4 _TwilightZenithColor;
                float4 _TwilightHorizonColor;

                float4 _NightZenithColor;
                float4 _NightHorizonColor;
                float4 _NightGroundColor;

                float4 _SunColor;
                float4 _TwilightSunColor;
                float _SunSize;
                float _SunHaloIntensity;
                float _SunHaloSharpness;
                float _StarIntensity;
            CBUFFER_END

            float Hash31(float3 p)
            {
                p = frac(p * float3(443.897, 441.423, 437.195));
                p += dot(p, p.yzx + 19.19);
                return frac((p.x + p.y) * p.z);
            }

            float3 RotateY(float3 dir, float angle)
            {
                float s = sin(angle);
                float c = cos(angle);
                return float3(dir.x * c + dir.z * s, dir.y, -dir.x * s + dir.z * c);
            }

            float3 GetSunDirection(float time01, float yawDegrees)
            {
                float pitchRad = radians((time01 * 360.0) - 90.0);
                float yawRad = radians(yawDegrees);

                float cosPitch = cos(pitchRad);
                return normalize(float3(
                    -cosPitch * sin(yawRad),
                    sin(pitchRad),
                    -cosPitch * cos(yawRad)
                ));
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionHCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.directionWS = TransformObjectToWorldDir(IN.positionOS.xyz, false);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 viewDir = normalize(IN.directionWS);
                float3 sunDir = GetSunDirection(_TimeOfDay, _SunOrbitYaw);

                // Smooth day-to-night factor and brief orange twilight peak right at the horizon
                float dayFactor = smoothstep(-0.08, 0.22, sunDir.y);
                float twilightFactor = smoothstep(-0.15, 0.0, sunDir.y) * (1.0 - smoothstep(0.0, 0.20, sunDir.y));

                float3 baseZenith = lerp(_NightZenithColor.rgb, _DayZenithColor.rgb, dayFactor);
                float3 baseHorizon = lerp(_NightHorizonColor.rgb, _DayHorizonColor.rgb, dayFactor);
                float3 baseGround = lerp(_NightGroundColor.rgb, _DayGroundColor.rgb, dayFactor);

                float3 currentZenith = lerp(baseZenith, _TwilightZenithColor.rgb, twilightFactor);
                float3 currentHorizon = lerp(baseHorizon, _TwilightHorizonColor.rgb, twilightFactor);

                float upFactor = pow(saturate(viewDir.y), _HorizonExponent);
                float3 upperSky = lerp(currentHorizon, currentZenith, upFactor);

                float downFactor = saturate(-viewDir.y * 4.0);
                float3 skyColor = lerp(upperSky, baseGround, downFactor);

                // Circling sun disc and glow
                float sunDot = dot(viewDir, sunDir);
                float sunAngle = acos(clamp(sunDot, -1.0, 1.0));

                float sunDisc = 1.0 - smoothstep(_SunSize * 0.85, _SunSize, sunAngle);
                float sunHalo = pow(saturate(sunDot), _SunHaloSharpness) * _SunHaloIntensity;

                float horizonVisibility = smoothstep(-0.10, 0.04, sunDir.y);
                float3 activeSunColor = lerp(_SunColor.rgb, _TwilightSunColor.rgb, twilightFactor);
                float3 finalSun = activeSunColor * (sunDisc + sunHalo) * horizonVisibility;

                // Rotating night stars
                float nightFactor = saturate(-sunDir.y * 3.5) * saturate(viewDir.y * 2.0);
                float starRotation = _TimeOfDay * 6.2831853;
                float3 rotatedDir = RotateY(viewDir, starRotation);
                float3 starGrid = floor(rotatedDir * 220.0);
                float starValue = step(0.9965, Hash31(starGrid));
                float3 stars = starValue * _StarIntensity * nightFactor;

                return half4(skyColor + finalSun + stars, 1.0);
            }
            ENDHLSL
        }
    }
}