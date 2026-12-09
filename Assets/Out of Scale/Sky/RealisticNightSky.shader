// Realistic night sky for the floating island.
//   Above the horizon: a photographed night sky (HDRI, equirectangular) with a large moon drawn from NASA's
//   LRO colour map, lit as a sphere, with a soft atmospheric glow around it.
//   Below the horizon: a moonlit sea of clouds seen from above, brighter toward the moon, with the city far
//   below glowing through the gaps and tinting the cloud undersides. Distant floating islands sit on the
//   horizon as dark silhouettes with a few lit windows.
Shader "OutOfScale/RealisticNightSky"
{
    Properties
    {
        [Header(Night sky photo)]
        [NoScaleOffset] _SkyTex ("Night sky HDRI (equirect)", 2D) = "black" {}
        _SkyExposure ("Sky exposure", Float) = 1
        _SkyRotation ("Sky rotation (deg)", Range(0, 360)) = 0
        _SkyTint ("Sky tint", Color) = (1, 1, 1, 1)

        [Header(Moon)]
        [NoScaleOffset] _MoonTex ("Moon colour map (equirect)", 2D) = "white" {}
        _MoonDir ("Moon direction (world)", Vector) = (0.3, 0.35, 0.88, 0)
        _MoonSize ("Moon radius (deg)", Range(0.25, 12)) = 4
        _MoonBrightness ("Moon brightness", Float) = 4
        _MoonPhase ("Moon phase light (x: side, y: up)", Vector) = (0.35, 0.15, 0, 0)
        _MoonSpin ("Moon face rotation (deg)", Range(0, 360)) = 0
        _MoonGlowColor ("Moon glow colour", Color) = (0.55, 0.62, 0.8, 1)
        _MoonGlow ("Moon glow strength", Float) = 0.35
        _MoonGlowSize ("Moon glow size (deg)", Float) = 9

        [Header(Horizon)]
        _HazeColor ("Horizon haze", Color) = (0.035, 0.045, 0.075, 1)
        _HazeHeight ("Haze height", Range(0.01, 0.5)) = 0.12

        [Header(Cloud sea below)]
        _SeaLit ("Cloud tops, moonlit", Color) = (0.42, 0.47, 0.6, 1)
        _SeaShadow ("Cloud shadows", Color) = (0.02, 0.025, 0.045, 1)
        _SeaCover ("Cloud cover", Range(0, 1)) = 0.62
        _SeaScale ("Cloud scale", Float) = 0.9
        _SeaSoftness ("Cloud edge softness", Range(0.02, 0.5)) = 0.16
        _SeaSpeed ("Cloud drift speed", Float) = 0.004
        _SeaBrightness ("Cloud brightness", Float) = 0.5

        [Header(City below)]
        _CityColor ("City light colour", Color) = (1, 0.58, 0.28, 1)
        _CityIntensity ("City light intensity", Float) = 3
        _CityDensity ("City size", Range(0, 1)) = 0.55
        _CityGlowOnClouds ("City glow on clouds", Float) = 0.35

        [Header(Distant islands)]
        _IslandColor ("Island silhouette", Color) = (0.008, 0.009, 0.016, 1)
        _IslandLights ("Island window lights", Color) = (1, 0.7, 0.38, 1)
        _IslandAzimuth ("Island azimuths (deg, relative to moon)", Vector) = (-38, 27, 71, -95)
        _IslandSize ("Island sizes (deg)", Vector) = (4.5, 2.6, 3.4, 2.0)
        _IslandHeight ("Island heights (deg above horizon)", Vector) = (1.2, 2.4, 0.6, 1.8)
        _IslandCount ("Island count", Range(0, 12)) = 9

        [Header(Far airships)]
        _ShipCount ("Far airship count", Range(0, 10)) = 6
        _ShipSpeed ("Far airship speed", Float) = 1

        [Header(High cloud wisps)]
        _WispCover ("Wisp cover", Range(0, 1)) = 0.45
        _WispBrightness ("Wisp brightness", Float) = 1
        _WispSpeed ("Wisp drift speed", Float) = 0.004
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_SkyTex);  SAMPLER(sampler_SkyTex);
            TEXTURE2D(_MoonTex); SAMPLER(sampler_MoonTex);

            CBUFFER_START(UnityPerMaterial)
                float _SkyExposure, _SkyRotation;
                float4 _SkyTint;
                float4 _MoonDir; float _MoonSize, _MoonBrightness; float4 _MoonPhase; float _MoonSpin;
                float4 _MoonGlowColor; float _MoonGlow, _MoonGlowSize;
                float4 _HazeColor; float _HazeHeight;
                float4 _SeaLit, _SeaShadow; float _SeaCover, _SeaScale, _SeaSoftness, _SeaSpeed, _SeaBrightness;
                float4 _CityColor; float _CityIntensity, _CityDensity, _CityGlowOnClouds;
                float4 _IslandColor, _IslandLights, _IslandAzimuth, _IslandSize, _IslandHeight; float _IslandCount;
                float _ShipCount, _ShipSpeed, _WispCover, _WispBrightness, _WispSpeed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            // ---------------------------------------------------------------- noise
            float Hash21(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
            float2 Hash22(float2 p) { float n = Hash21(p); return float2(n, Hash21(p + n + 17.7)); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3 - 2 * f);
                return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), u.x), lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), u.x), u.y);
            }
            float Fbm(float2 p, int octaves)
            {
                float v = 0, a = 0.5;
                float2x2 rot = float2x2(0.8, -0.6, 0.6, 0.8);
                for (int k = 0; k < octaves; k++) { v += a * Noise(p); p = mul(rot, p) * 2.03 + 11.7; a *= 0.5; }
                return v;
            }

            // ---------------------------------------------------------------- sky photo
            float3 SkyPhoto(float3 d)
            {
                float az = atan2(d.x, d.z) + radians(_SkyRotation);
                float2 uv = float2(frac(az / (2 * PI) + 0.5), asin(clamp(d.y, -1, 1)) / PI + 0.5);
                uv.y = max(uv.y, 0.5); // the photo's lower half is ignored: the cloud sea replaces it
                return SAMPLE_TEXTURE2D_LOD(_SkyTex, sampler_SkyTex, uv, 0).rgb * _SkyExposure * _SkyTint.rgb;
            }

            // the photo's own colour just above the horizon in this direction: the haze everything fades into
            float3 HorizonColor(float3 d)
            {
                float3 h = normalize(float3(d.x, 0.035, d.z));
                return SkyPhoto(h) * 0.95;
            }

            // ---------------------------------------------------------------- moon
            // returns colour (rgb) and coverage (a) of the moon disc
            float4 Moon(float3 d, float3 md)
            {
                float3 right = normalize(cross(float3(0, 1, 0), md));
                float3 up = cross(md, right);
                float r = tan(radians(_MoonSize));
                float2 p = float2(dot(d, right), dot(d, up)) / max(dot(d, md), 1e-4) / r;
                float rr = length(p);
                if (dot(d, md) <= 0 || rr > 1.05) return 0;
                float edge = max(fwidth(rr) * 1.5, 1e-4);
                float cover = 1 - smoothstep(1 - edge, 1, rr);
                float z = sqrt(saturate(1 - rr * rr));
                float3 n = float3(p, z);                       // sphere normal, z toward the viewer
                float s = radians(_MoonSpin), cs = cos(s), sn = sin(s);
                float3 nr = float3(n.x * cs - n.y * sn, n.x * sn + n.y * cs, n.z);
                float2 muv = float2(frac(atan2(nr.x, nr.z) / (2 * PI) + 0.5), asin(clamp(nr.y, -1, 1)) / PI + 0.5);
                float3 albedo = SAMPLE_TEXTURE2D_LOD(_MoonTex, sampler_MoonTex, muv, 0).rgb;
                float3 L = normalize(float3(_MoonPhase.x, _MoonPhase.y, 1));
                float mu0 = saturate(dot(n, L)), mu = z;
                float lommel = mu0 / max(mu0 + mu, 1e-3) * 2;   // the moon's flat, dusty look: Lommel-Seeliger
                float3 col = albedo * lommel * _MoonBrightness + albedo * 0.004; // faint earthshine on the dark side
                return float4(col, cover);
            }

            // ---------------------------------------------------------------- distant islands
            // returns silhouette colour (rgb) and coverage (a)
            float4 Islands(float az, float el)
            {
                float4 o = 0;
                float mAz = atan2(_MoonDir.x, _MoonDir.z);
                [loop] for (int i = 0; i < 12; i++)
                {
                    if (i >= (int)_IslandCount) break;
                    float hA = Hash21(float2(i, 1.37)), hS = Hash21(float2(i, 7.11)), hH = Hash21(float2(i, 3.9));
                    float sizeDeg = i < 4 ? _IslandSize[i] : lerp(0.7, 2.0, hS);
                    float azDeg = i < 4 ? _IslandAzimuth[i] : lerp(-175, 175, hA);
                    float hDeg = i < 4 ? _IslandHeight[i] : lerp(-0.4, 2.2, hH);
                    float s = radians(sizeDeg);
                    float ca = mAz + radians(azDeg);
                    float dx = az - ca; dx = dx - 2 * PI * round(dx / (2 * PI));
                    float x = dx / s, y = (el - radians(hDeg)) / s;
                    if (abs(x) > 1.1 || y < -1.6 || y > 0.8) continue;
                    // rock underside: tapers to a point, ragged
                    float prof = 1.05 * pow(saturate(1 - x * x), 0.65) * (0.8 + 0.35 * Noise(float2(x * 7 + i * 13, i)));
                    float rock = step(abs(x), 1) * step(-prof, y) * step(y, 0);
                    // town on top: blocks, domes, spires, smokestacks
                    float cell = floor(x * 9 + i * 31);
                    float h = Hash21(float2(cell, i));
                    float town = (0.06 + 0.24 * h) * saturate(1 - x * x * 1.3);
                    float spire = step(0.86, h) * step(abs(frac(x * 9) - 0.5), 0.12) * 0.18;
                    float bld = step(abs(x), 0.85) * step(0, y) * step(y, town + spire);
                    float cov = saturate(rock + bld);
                    if (cov <= 0) continue;
                    // a few warm windows in the town and along the rock lip
                    float2 wg = float2(x * 38, y * 30);
                    float win = step(0.84, Hash21(floor(wg) + i * 7)) * step(abs(frac(wg.x) - 0.5), 0.25) * step(abs(frac(wg.y) - 0.5), 0.25);
                    win *= step(-0.08, y) * step(y, town * 0.9);
                    float3 c = _IslandColor.rgb + _IslandLights.rgb * win * 1.5;
                    o = float4(lerp(o.rgb, c, cov), max(o.a, cov));
                }
                return o;
            }

            // ---------------------------------------------------------------- far airships
            // small cigar-shaped silhouettes crossing the horizon, with a gondola and a blinking red light
            float4 FarShips(float az, float el)
            {
                float4 o = 0;
                [loop] for (int i = 0; i < 10; i++)
                {
                    if (i >= (int)_ShipCount) break;
                    float h1 = Hash21(float2(i, 11.3)), h2 = Hash21(float2(i, 5.7)), h3 = Hash21(float2(i, 2.1));
                    float dir = h3 > 0.5 ? 1 : -1;
                    float ca = h1 * 2 * PI + _Time.y * lerp(0.0015, 0.005, h2) * _ShipSpeed * dir;
                    float s = radians(lerp(0.35, 0.9, h2));
                    float dx = az - ca; dx = dx - 2 * PI * round(dx / (2 * PI));
                    float x = dx / s * dir, y = (el - radians(lerp(1.2, 9, h3))) / s;
                    if (abs(x) > 1.3 || abs(y) > 0.8) continue;
                    float body = step(x * x + y * y / 0.07, 1);
                    float fin = step(-1.05, x) * step(x, -0.75) * step(abs(y), 0.28 * saturate((-x - 0.75) / 0.3));
                    float gond = step(abs(x - 0.05), 0.25) * step(-0.42, y) * step(y, -0.26);
                    float cov = saturate(body + fin + gond);
                    float win = gond * step(0.5, frac(x * 12)) * step(-0.38, y) * step(y, -0.31);
                    float blink = step(0.88, frac(_Time.y * 0.6 + h1 * 7));
                    float nav = step(length(float2(x + 0.95, y)), 0.06) * blink;
                    float3 c = _IslandColor.rgb * 1.5 + _IslandLights.rgb * win * 1.2 + float3(3, 0.2, 0.15) * nav;
                    o = float4(lerp(o.rgb, c, max(cov, nav)), max(o.a, max(cov, nav)));
                }
                return o;
            }

            // ---------------------------------------------------------------- high cloud wisps
            // thin moonlit streaks high above, drifting slowly: returns colour (rgb) and opacity (a)
            float4 Wisps(float3 d, float3 md)
            {
                if (d.y < 0.01) return 0;
                float t = 1.0 / max(d.y, 0.03);
                float2 p = d.xz * t * 0.09 + _Time.y * _WispSpeed * float2(1, 0.25);
                p = float2(p.x * 0.55, p.y * 1.6);                          // stretched along the wind
                float w = Fbm(p + Fbm(p * 0.7 + 4.2, 3) * 0.8, 5);
                float dens = smoothstep(1 - _WispCover, 1 - _WispCover + 0.3, w);
                dens *= smoothstep(0.01, 0.12, d.y) * (1 - smoothstep(0.55, 0.95, d.y));
                float near = exp(-degrees(acos(clamp(dot(d, md), -1, 1))) / 18);   // lit silver near the moon
                float3 c = HorizonColor(d) * 1.6 + _MoonGlowColor.rgb * near * 0.5;
                return float4(c * _WispBrightness, dens * 0.55);
            }

            // ---------------------------------------------------------------- cloud sea + city, seen from above
            float3 Below(float3 d, float3 md)
            {
                float down = max(-d.y, 1e-3);
                float2 flat = normalize(d.xz + 1e-5);
                float2 mflat = normalize(md.xz + 1e-5);
                float toMoon = dot(flat, mflat) * 0.5 + 0.5;

                // cloud deck
                float t = 1.0 / down;
                float2 p = d.xz * t * _SeaScale + _Time.y * _SeaSpeed * float2(1, 0.3);
                float far = saturate((t - 3) / 20);                       // fewer octaves into the distance: no shimmer at the horizon
                int oct = far > 0.6 ? 2 : (far > 0.25 ? 3 : 5);
                // domain warp: big billowing cloud shapes instead of choppy noise
                float2 w = float2(Fbm(p * 0.45 + 1.7, 3), Fbm(p * 0.45 + 8.3, 3));
                p += (w - 0.5) * 1.6;
                float n = Fbm(p, oct);
                float cover = smoothstep(1 - _SeaCover - _SeaSoftness, 1 - _SeaCover + _SeaSoftness, n);
                float core = smoothstep(1 - _SeaCover, 1 - _SeaCover + 0.35, n);   // thick middles of each cloud
                // light from the moon side: sample toward the moon, thinner there = lit edge
                float n2 = Fbm(p + mflat * 0.08, oct);
                float lit = saturate((n - n2) * 6 + 0.55);
                float forward = pow(toMoon, 4);                            // brighter toward the moon
                float moonHigh = saturate(md.y * 2.5 + 0.25);
                float3 cloud = lerp(_SeaShadow.rgb, _SeaLit.rgb, lit * (0.55 + 0.45 * core)) * (0.45 + 1.6 * forward) * moonHigh * _SeaBrightness;

                // city far below the clouds: districts of small warm points, faint glow, only seen through the gaps
                float t2 = 4.0 / down;
                float2 q = d.xz * t2 * 0.6;
                float district = smoothstep(1 - _CityDensity, 1 - _CityDensity + 0.3, Fbm(q * 0.25 + 3.1, 4));
                float2 g = q * 7;
                float2 cellId = floor(g);
                float2 jitter = Hash22(cellId) * 0.7 + 0.15;
                float dist = length(frac(g) - jitter);
                float pointSize = lerp(0.07, 0.025, saturate(far * 2));
                // lights follow streets: two crossing street grids at an angle, lamps mostly along them
                float2 sq = mul(float2x2(0.86, -0.5, 0.5, 0.86), q) * 2.2;
                float streets = max(1 - smoothstep(0.0, 0.12, abs(frac(sq.x) - 0.5) * 2 - 0.85), 1 - smoothstep(0.0, 0.12, abs(frac(sq.y) - 0.5) * 2 - 0.85));
                float lights = smoothstep(pointSize, 0, dist) * step(0.4, Hash21(cellId + 5.3)) * district * lerp(0.25, 1, streets);
                float glow = district * 0.025;
                float3 city = _CityColor.rgb * (lights * 2 + glow) * _CityIntensity * (1 - far * 0.8);
                float3 gapFloor = _SeaShadow.rgb * 0.35;                    // what's under the clouds: dark ground and haze

                // the city's glow lights the cloud undersides and shows through the gaps
                float3 col = lerp(gapFloor + city, cloud, cover);
                col += _CityColor.rgb * glow * _CityGlowOnClouds * cover * (1 - lit) * _CityIntensity;

                // into the distance: haze over everything
                float haze = 1 - exp(-t * 0.06);
                return lerp(col, HorizonColor(d), haze);
            }

            float4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 md = normalize(_MoonDir.xyz);
                float el = asin(clamp(d.y, -1, 1));
                float az = atan2(d.x, d.z);

                float3 col;
                if (d.y >= 0)
                {
                    col = SkyPhoto(d);
                    // atmospheric glow around the moon, two falloffs: tight aureole + wide scatter
                    float ang = degrees(acos(clamp(dot(d, md), -1, 1)));
                    float g = exp(-max(ang - _MoonSize, 0) / (_MoonGlowSize * 0.18)) * 0.6 + exp(-ang / _MoonGlowSize) * 0.4;
                    col += _MoonGlowColor.rgb * g * _MoonGlow;
                    float4 m = Moon(d, md);
                    col = lerp(col, m.rgb, m.a);
                    float4 wsp = Wisps(d, md);
                    col = lerp(col, wsp.rgb, wsp.a);
                    // haze thickens toward the horizon, lifted on the moon's side
                    float2 flat = normalize(d.xz + 1e-5), mflat = normalize(md.xz + 1e-5);
                    float toMoon = pow(dot(flat, mflat) * 0.5 + 0.5, 6);
                    float hz = exp(-el / _HazeHeight);
                    col = lerp(col, HorizonColor(d) + _HazeColor.rgb * 0.3 * toMoon, hz * (1 - m.a) * 0.6);
                }
                else
                {
                    col = Below(d, md);
                }

                // horizon seam: sky haze and cloud-sea haze meet smoothly
                float seam = 1 - smoothstep(0, 0.025, abs(d.y));
                col = lerp(col, HorizonColor(d), seam * 0.85);

                float4 isl = Islands(az, el);
                float3 islCol = isl.rgb + HorizonColor(d) * 0.3;    // distance haze over the silhouettes
                col = lerp(col, islCol, isl.a * 0.92);
                float4 shp = FarShips(az, el);
                col = lerp(col, shp.rgb + HorizonColor(d) * 0.35, shp.a * 0.9);
                return float4(col, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
