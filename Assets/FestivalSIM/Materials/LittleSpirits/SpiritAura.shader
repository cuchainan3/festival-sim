Shader "FestivalSIM/Spirit Aura"
{
    Properties { _Vanish("Disperse",Range(0,1)) = 0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+2" "RenderType"="Transparent" }
        Pass
        {
            // Only the far surface contributes. Depth from the ghost occludes its own glow.
            Cull Front
            Blend One One
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Vanish;
            CBUFFER_END
            struct Attributes
            {
                float3 pos : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 view : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Attributes i)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = TransformObjectToWorld(i.pos);
                o.pos = TransformWorldToHClip(p);
                o.normal = TransformObjectToWorldNormal(i.normal);
                o.view = GetWorldSpaceViewDir(p);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float v = saturate(-dot(normalize(i.normal),normalize(i.view)));
                float strength = pow(v,6) * (0.95 + 0.06*sin(2.8*_Time.y + i.pos.w*8));
                return half4(half3(0.062,0.215,0.41)*strength * (1-smoothstep(0.1,0.95,_Vanish)), 0);
            }
            ENDHLSL
        }
    }
}
