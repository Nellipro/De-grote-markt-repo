Shader "Custom/SkySphereWithSun"
{
    Properties
    {
        [Header(Cycle Controls)]
        _TimeOfDay ("Time Of Day", Range(0.0, 1.0)) = 0.42
        _SunOrbitYaw ("Sun Orbit Yaw", Range(0.0, 360.0)) = 170.0
        _HorizonExponent ("Horizon Sharpness", Range(0.1, 2.0)) = 0.65
        [Toggle] _UseObjectSpaceDir ("Use Object Space Direction", Float) = 1.0
        [ToggleUI] _RenderAtFarPlane ("Render At Far Plane", Float) = 1.0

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

        [Header(Night Stars)]
        _StarIntensity ("Star Intensity", Range(0.0, 3.0)) = 1.4
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Background"
            "PreviewType" = "Skybox"
            "DisableBatching" = "True"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _TimeOfDay;
            float _SunOrbitYaw;
            float _HorizonExponent;
            float _UseObjectSpaceDir;
            float _RenderAtFarPlane;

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
        ENDHLSL

        Pass
        {
            Name "SkySpherePass"
            Tags { "LightMode" = "UniversalForward" }

            Cull Off
            ZWrite Off
            ZTest LEqual
            ZClip False

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 skyDirection : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash31(float3 p)
            {
                p = frac(p * float3(443.897, 441.423, 437.195));
                p += dot(p, p.yzx + 19.19);
                return frac((p.x + p.y) * p.z);
            }

            float3 RotateY(float3 dir, float angle)
            {
                float s, c;
                sincos(angle, s, c);
                return float3(dir.x * c + dir.z * s, dir.y, -dir.x * s + dir.z * c);
            }

            float3 GetSunDirection(float time01, float yawDegrees)
            {
                float pitchRad = radians((time01 * 360.0) - 90.0);
                float yawRad = radians(yawDegrees);

                float sinPitch, cosPitch, sinYaw, cosYaw;
                sincos(pitchRad, sinPitch, cosPitch);
                sincos(yawRad, sinYaw, cosYaw);
                return float3(-cosPitch * sinYaw, sinPitch, -cosPitch * cosYaw);
            }

            float GetSunDisc(float3 viewDir, float3 sunDir)
            {
                // Squared chord length preserves the angular radius without acos.
                float3 delta = viewDir - sunDir;
                float distanceSquared = dot(delta, delta);
                float inner = 2.0 * sin(_SunSize * 0.425);
                float outer = 2.0 * sin(_SunSize * 0.5);
                float edge = (inner * inner + outer * outer) * 0.5;
                float feather = max(outer * outer - edge, 0.5 * fwidth(distanceSquared));
                return 1.0 - smoothstep(edge - feather, edge + feather, distanceSquared);
            }

            float GetStars(float3 viewDir)
            {
                float3 grid = RotateY(viewDir, _TimeOfDay * TWO_PI) * 220.0;
                float pixelWidth = max(length(ddx(grid)), length(ddy(grid)));
                float seed = Hash31(floor(grid));
                float variation = saturate((seed - 0.988) / 0.012);
                float radius = lerp(0.20, 0.34, variation);
                float feather = clamp(pixelWidth * 0.5, 0.02, 0.14);
                float distanceToCenter = length(frac(grid) - 0.5);
                float coverage = 1.0 - smoothstep(radius - feather, radius + feather, distanceToCenter);
                float resolvedSize = radius / max(radius, pixelWidth * 0.5);

                // Fade subpixel stars while keeping every point within its own cell.
                return coverage * variation * resolvedSize * resolvedSize;
            }

            Varyings vert(Attributes input)
            {
                Varyings output = (Varyings)0;

                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                if (_RenderAtFarPlane >= 0.5)
                {
                    // Set depth after the per-eye projection and keep that eye's XY and W.
                    output.positionCS.z = output.positionCS.w * UNITY_RAW_FAR_CLIP_VALUE;
                }

                float3 worldDir = TransformObjectToWorldDir(input.positionOS.xyz, false);
                output.skyDirection = lerp(worldDir, input.positionOS.xyz, step(0.5, _UseObjectSpaceDir));

                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 viewDir = normalize(input.skyDirection);
                float3 sunDir = GetSunDirection(_TimeOfDay, _SunOrbitYaw);

                float dayFactor = smoothstep(-0.08, 0.22, sunDir.y);
                float twilightFactor = smoothstep(-0.15, 0.0, sunDir.y) * (1.0 - smoothstep(0.0, 0.20, sunDir.y));

                float3 baseZenith = lerp(_NightZenithColor.rgb, _DayZenithColor.rgb, dayFactor);
                float3 baseHorizon = lerp(_NightHorizonColor.rgb, _DayHorizonColor.rgb, dayFactor);
                float3 baseGround = lerp(_NightGroundColor.rgb, _DayGroundColor.rgb, dayFactor);

                float3 currentZenith = lerp(baseZenith, _TwilightZenithColor.rgb, twilightFactor);
                float3 currentHorizon = lerp(baseHorizon, _TwilightHorizonColor.rgb, twilightFactor);

                float upFactor = pow(saturate(viewDir.y), max(1e-4, _HorizonExponent));
                float3 upperSky = lerp(currentHorizon, currentZenith, upFactor);

                float downFactor = saturate(-viewDir.y * 4.0);
                float3 skyColor = lerp(upperSky, baseGround, downFactor);

                float sunDisc = GetSunDisc(viewDir, sunDir);
                float sunDot = saturate(dot(viewDir, sunDir));
                float sunHalo = pow(sunDot, max(1.0, _SunHaloSharpness)) * _SunHaloIntensity;

                float horizonVisibility = smoothstep(-0.10, 0.04, sunDir.y);
                float3 activeSunColor = lerp(_SunColor.rgb, _TwilightSunColor.rgb, twilightFactor);
                float3 finalSun = activeSunColor * (sunDisc + sunHalo) * horizonVisibility;

                float stars = 0.0;
                // Only branch on material-wide values so pixel derivatives remain valid.
                UNITY_BRANCH
                if (sunDir.y < 0.0 && _StarIntensity > 0.0)
                {
                    float nightFactor = saturate(-sunDir.y * 3.5) * saturate(viewDir.y * 2.0);
                    stars = GetStars(viewDir) * _StarIntensity * nightFactor;
                }

                return half4(skyColor + finalSun + stars, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}