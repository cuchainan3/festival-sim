Shader "FestivalSIM/HoneySmoke"
{
    Properties { _Age("Seconds since extinguishing", Float) = 0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            Cull Off
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Age;
            CBUFFER_END
            struct Input
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings Vert(Input input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = input.uv;
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float h = input.uv.x;
                float x = 2 * input.uv.y - 1;
                float birth = _Age - h * 1.35;
                float density = smoothstep(0, 0.18, birth) * (1 - smoothstep(0.55, 1.30, birth));
                density *= smoothstep(0, 0.04, h) * (1 - smoothstep(0.48, 1, h));
                float fold = sin(15 * h - 5 * _Age) * 0.38 * h;
                float core = x - fold;
                float wisp = x + fold;
                float profile = 0.36 * exp2(-15 * core * core) + 0.17 * exp2(-6 * wisp * wisp);
                return half4(0.59, 0.80, 0.88, profile * density);
            }
            ENDHLSL
        }
    }
}
