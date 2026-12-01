// DRSTi water for URP, built for Meta Quest 3S (mobile GPU, single-pass instanced stereo).
// No depth texture, no reflections/refraction. Shoreline comes from a baked "distance to shore" texture
// supplied by WaterSystem.cs, so foam and surf bands follow the real coastline of the terrain.
Shader "DRSTi/Water"
{
    Properties
    {
        [Header(Colours)]
        _ShallowColor ("Shallow colour", Color) = (0.20, 0.72, 0.74, 0.70)
        _DeepColor ("Deep colour", Color) = (0.02, 0.16, 0.30, 0.95)
        _SkyColor ("Sky reflection colour", Color) = (0.62, 0.78, 0.92, 1)
        _FoamColor ("Foam colour", Color) = (1, 1, 1, 1)
        _DeepDistance ("Distance from shore to deep colour (m)", Float) = 150

        [Header(Shoreline)]
        _EdgeFade ("Soft edge on the beach (m)", Float) = 4
        _FoamWidth ("Shore foam width (m)", Float) = 15
        _SurfZone ("Surf zone width (m)", Float) = 90
        _BandSpacing ("Distance between incoming waves (m)", Float) = 25
        _BandSpeed ("Incoming waves per second", Float) = 0.12

        [Header(Waves)]
        _WaveHeight ("Swell height (m)", Float) = 0.3
        _WaveLength ("Ripple length (m)", Float) = 60
        _WaveSpeed ("Wave speed", Float) = 1
        _WaveDir ("Wave direction (x, z)", Vector) = (-1, 0, 0.3, 0)
        _GlintSharpness ("Sun glint sharpness", Float) = 180
        _GlintStrength ("Sun glint strength", Float) = 1.5

        [HideInInspector] _ShoreTex ("Shore data (runtime)", 2D) = "white" {}
        [HideInInspector] _TerrainRect ("Terrain rect (runtime)", Vector) = (0, 0, 1, 1)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "WaterForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_ShoreTex);
            SAMPLER(sampler_ShoreTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _ShallowColor;
                float4 _DeepColor;
                float4 _SkyColor;
                float4 _FoamColor;
                float  _DeepDistance;
                float  _EdgeFade;
                float  _FoamWidth;
                float  _SurfZone;
                float  _BandSpacing;
                float  _BandSpeed;
                float  _WaveHeight;
                float  _WaveLength;
                float  _WaveSpeed;
                float4 _WaveDir;
                float  _GlintSharpness;
                float  _GlintStrength;
                float4 _ShoreTex_ST;
                float4 _TerrainRect;   // xy = min corner (world x,z), zw = size
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float  fogFactor  : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // ---------- helpers ----------
            float2 ShoreUV(float2 xz)
            {
                return (xz - _TerrainRect.xy) / max(_TerrainRect.zw, 1e-3);
            }

            // Signed distance to the shoreline in metres (+ = water, - = land).
            float ShoreDistance(float2 xz)
            {
                return SAMPLE_TEXTURE2D_LOD(_ShoreTex, sampler_ShoreTex, ShoreUV(xz), 0).g;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // Three directional sine waves. Returns height; outputs the surface normal.
            float Waves(float2 xz, float t, float wavelength, float amplitude, out float3 normalWS)
            {
                float2 d0 = normalize(_WaveDir.xz + float2(1e-4, 0));
                float2 d1 = float2(d0.x * 0.866 - d0.y * 0.5, d0.x * 0.5 + d0.y * 0.866);
                float2 d2 = float2(d0.x * 0.866 + d0.y * 0.5, -d0.x * 0.5 + d0.y * 0.866);

                float k0 = 6.2831853 / max(wavelength, 0.01);
                float k1 = k0 * 1.73;
                float k2 = k0 * 2.91;
                float a0 = amplitude * 0.5;
                float a1 = a0 * 0.45;
                float a2 = a0 * 0.22;
                float w0 = sqrt(9.81 * k0) * _WaveSpeed;
                float w1 = sqrt(9.81 * k1) * _WaveSpeed;
                float w2 = sqrt(9.81 * k2) * _WaveSpeed;

                float p0 = k0 * dot(d0, xz) - w0 * t;
                float p1 = k1 * dot(d1, xz) - w1 * t + 1.7;
                float p2 = k2 * dot(d2, xz) - w2 * t + 4.1;

                float h = a0 * sin(p0) + a1 * sin(p1) + a2 * sin(p2);
                float dx = a0 * k0 * d0.x * cos(p0) + a1 * k1 * d1.x * cos(p1) + a2 * k2 * d2.x * cos(p2);
                float dz = a0 * k0 * d0.y * cos(p0) + a1 * k1 * d1.y * cos(p1) + a2 * k2 * d2.y * cos(p2);
                normalWS = normalize(float3(-dx, 1.0, -dz));
                return h;
            }

            // ---------- vertex ----------
            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                float3 ws = TransformObjectToWorld(input.positionOS.xyz);

                // Long, gentle swell moves the mesh; calmer close to the beach.
                float dist = ShoreDistance(ws.xz);
                float atten = saturate(dist / max(_SurfZone, 1e-3));
                float3 n;
                ws.y += Waves(ws.xz, _Time.y, _WaveLength * 4.0, _WaveHeight, n) * atten;

                o.positionWS = ws;
                o.positionCS = TransformWorldToHClip(ws);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // ---------- fragment ----------
            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float3 ws = i.positionWS;
                float dist = ShoreDistance(ws.xz);
                clip(dist);                                  // land: no water

                float t = _Time.y;

                // Ripple normal for lighting (fine detail), flattened in the surf.
                float3 nRipple;
                Waves(ws.xz, t, _WaveLength, _WaveHeight * 0.6, nRipple);
                float calm = saturate(dist / max(_SurfZone, 1e-3));
                float3 n = normalize(lerp(float3(0, 1, 0), nRipple, 0.35 + 0.65 * calm));

                float3 V = GetWorldSpaceNormalizeViewDir(ws);
                Light sun = GetMainLight();
                float3 L = sun.direction;

                // Water body colour: shallow near the shore, deep offshore.
                float deepT = saturate(dist / max(_DeepDistance, 1e-3));
                float4 water = lerp(_ShallowColor, _DeepColor, deepT);

                float ndl = saturate(dot(n, L));
                float3 ambient = SampleSH(n);
                float3 col = water.rgb * (ambient + sun.color * (0.35 + 0.65 * ndl));

                // Sky reflection (Fresnel) and sun glint.
                float fres = pow(1.0 - saturate(dot(n, V)), 5.0) * 0.85 + 0.05;
                col = lerp(col, _SkyColor.rgb * (ambient + sun.color * 0.6), fres);
                float3 H = normalize(L + V);
                col += sun.color * pow(saturate(dot(n, H)), _GlintSharpness) * _GlintStrength;

                // Foam: a band at the waterline + incoming wave lines rolling towards the beach.
                float nse = ValueNoise(ws.xz * (4.0 / max(_BandSpacing, 0.1)) + t * 0.15);
                float shore = 1.0 - saturate(dist / max(_FoamWidth, 1e-3));
                float zone = 1.0 - saturate(dist / max(_SurfZone, 1e-3));
                float phase = frac(dist / max(_BandSpacing, 0.1) + t * _BandSpeed);
                float band = smoothstep(0.0, 0.07, phase) * (1.0 - smoothstep(0.07, 0.35, phase));
                float foam = shore * shore * 1.3 + band * zone * zone;
                foam = saturate(foam * (0.55 + 0.75 * nse) - 0.08);

                col = lerp(col, _FoamColor.rgb * (ambient + sun.color * 0.85), foam);

                float alpha = lerp(water.a, 1.0, fres * 0.5);
                alpha = max(alpha, foam);
                alpha *= saturate(dist / max(_EdgeFade, 1e-3));   // soft, wet edge on the sand

                col = MixFog(col, i.fogFactor);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
