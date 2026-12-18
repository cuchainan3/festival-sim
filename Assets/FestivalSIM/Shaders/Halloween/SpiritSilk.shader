Shader "FestivalSIM/Spirit Silk"
{
    Properties
    {
        _Faces("Expressions", 2D) = "black" {}
        _Oils("Harvest oil atlas", 2D) = "white" {}
        [Normal] _Impasto("Impasto", 2D) = "bump" {}
        _Tile("Face atlas offset", Vector) = (0,0,0,0)
        _Tint("Hem tint", Color) = (0.3,0.85,0.77,1)
        _PaintStrength("Oil brush strength", Range(0,1)) = 0.28
        _Vanish("Disperse", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Cull Back
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Faces);
            SAMPLER(sampler_Faces);
            TEXTURE2D(_Oils);
            SAMPLER(sampler_Oils);
            TEXTURE2D(_Impasto);
            SAMPLER(sampler_Impasto);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tile, _Tint;
                float _PaintStrength, _Vanish;
            CBUFFER_END
            struct Input
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                float2 paint : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 view : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 mask : TEXCOORD3;
                float3 local : TEXCOORD4;
                float2 paint : TEXCOORD5;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Input i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 world = TransformObjectToWorld(i.positionOS);
                o.pos = TransformWorldToHClip(world);
                o.normal = TransformObjectToWorldNormal(i.normalOS);
                o.view = GetWorldSpaceViewDir(world);
                o.uv = i.uv;
                o.mask = i.color;
                o.local = i.positionOS;
                o.paint = i.paint;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // R = height, G = face mask, B = occlusion in folds and under the hem.
                float3 n = normalize(i.normal);
                float facing = saturate(dot(n,normalize(i.view)));
                // The ivory swatch of the candle's own oil atlas. UVs follow the animated cloth.
                float2 uv = float2(0.257,0.007) + i.paint * 0.236;
                float3 paint = SAMPLE_TEXTURE2D(_Oils,sampler_Oils,uv).rgb;
                float3 ridges = UnpackNormal(SAMPLE_TEXTURE2D(_Impasto,sampler_Impasto,uv));
                float pigment = saturate(1.45*(dot(paint,float3(0.3,0.6,0.1))-0.43) + 0.71*ridges.x - 0.48*ridges.y);
                // Fade the texture across the cheeks without flattening the lighting or edge glow.
                float2 faceOffset = i.uv - 0.5;
                float cheeks = i.mask.g * (1 - smoothstep(0.16,0.43,dot(faceOffset,faceOffset)));
                float strength = _PaintStrength * (1 - 0.65*cheeks);
                float key = saturate(0.46 + 0.45*dot(n,normalize(float3(-0.54,0.76,-0.4))) + 0.18*(pigment-0.5)*strength);
                float h = i.mask.r;
                float3 ice = _Tint.rgb;
                float3 shadows = float3(0.09,0.18,0.33);
                float3 ivory = float3(1.0,0.96,0.86);
                float grain = smoothstep(0.18,0.87,pigment);
                float brush = lerp(0.60,grain,strength);
                float3 dye = lerp(ice*0.89,ivory,smoothstep(-0.15,0.68,h));
                float shade = saturate(0.08 + key*0.52 + 0.30*facing + 0.1*(brush-0.5));
                float3 col = lerp(shadows, dye, shade);
                col *= lerp(0.76,1.07,brush) * lerp(0.34,1.0,i.mask.b);
                col += 0.052 * smoothstep(0.73,0.98,key) * lerp(float3(0.88,0.83,0.76),paint,strength) * i.mask.b;
                float rim = pow(1-facing,2.6);
                col += ice * (0.058 + 0.12*pow(1-h,3))*i.mask.b;
                col = lerp(col,float3(0.57,0.85,1.0),rim*i.mask.b*0.83);
                col = lerp(col, min(col,0.865) + max(col-0.865,0)*0.42,0.94);
                float2 painted = i.uv + 0.023*ridges.xy*strength;
                float2 faceUV = (clamp(painted,0.003,0.997) + _Tile.xy) / float2(3,2);
                half4 face = SAMPLE_TEXTURE2D(_Faces,sampler_Faces,faceUV);
                float mask = i.mask.g * step(0,min(i.uv.x,i.uv.y)) * step(max(i.uv.x,i.uv.y),1);
                col = lerp(col,face.rgb * (0.83 + 0.25*brush),face.a * mask);
                // A soft, curling edge travels from the skirt to the crown as the spirit leaves.
                float wave = 0.056*sin(18*i.local.x+7*i.local.y) + 0.045*sin(21*i.local.z-14*i.local.y);
                float edge = h + 0.32 + wave + 0.21*(grain-0.5)*_Vanish - 1.63*_Vanish;
                float opacity = smoothstep(0,0.19,edge) * (1-smoothstep(0.23,1,_Vanish));
                clip(opacity - 0.002);
                col += (1-smoothstep(0.07,0.27,edge)) * 0.68 * float3(0.29,0.72,1);
                return half4(col,opacity * lerp(0.85,1.0,smoothstep(0,0.35,h)));
            }
            ENDHLSL
        }
    }
}
