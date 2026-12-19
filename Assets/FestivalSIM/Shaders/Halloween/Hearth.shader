Shader "FestivalSIM/Moonbrew/Hearth"
{
 Properties {
  [MainTexture] _BaseMap ("Candle oil paint", 2D) = "white" {}
  [Normal] _BumpMap ("Brush relief", 2D) = "bump" {}
  _FlowS ("Cycle sine", Float) = 0
  _FlowC ("Cycle cosine", Float) = 1
 }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
  Pass
  {
   Name "Hearth"
   Tags { "LightMode"="SRPDefaultUnlit" }
   Blend One OneMinusSrcAlpha
   ZWrite Off
   Cull Back
   HLSLPROGRAM
   #pragma target 3.0
   #pragma vertex Vert
   #pragma fragment Frag
   #pragma multi_compile_instancing
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
   TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
   CBUFFER_START(UnityPerMaterial)
    float _FlowS, _FlowC;
   CBUFFER_END
   struct VIn {
     float4 positionOS:POSITION;
     float2 uv:TEXCOORD0;
     float2 field:TEXCOORD1;
     UNITY_VERTEX_INPUT_INSTANCE_ID
   };
   struct VOut {
     float4 positionCS:SV_POSITION;
     float2 uv:TEXCOORD0;
     float2 field:TEXCOORD1;
     float phase:TEXCOORD2;
     float edge:TEXCOORD3;
     UNITY_VERTEX_OUTPUT_STEREO
   };
   VOut Vert(VIn v) {
     UNITY_SETUP_INSTANCE_ID(v);
     VOut o;
     UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
     o.positionCS=TransformObjectToHClip(v.positionOS.xyz);
     o.uv=v.uv;
     o.field=v.field;
     float3 view=GetWorldSpaceNormalizeViewDir(TransformObjectToWorld(v.positionOS.xyz));
     float3 radial=TransformObjectToWorldNormal(float3(v.positionOS.x,0,v.positionOS.z));
     o.edge=abs(dot(radial,view));
     o.phase=atan2(_FlowS,_FlowC);
     return o;
   }
   half4 Frag(VOut i):SV_Target
   {
     UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
     float core=step(1.5,i.field.x);
     float x=(i.field.x-2.0*core)*6.2831853;
     float y=i.field.y;
     float t=i.phase;
     // A vertical current carries short-lived peaks up through the curled edges.
     float rise=6.1*y-13*t;
     float plume=sin(7*x+rise+.55*sin(4*x-5*t))*.60 + sin(5*x-7.8*y+15*t+1.8)*.40;
     float bend=sin(8*x+5*y-11*t+1.4)*.65+sin(11*x-8*y+16*t)*.35;
     float a=x+.041*y*bend+.018*plume+.018*y*sin(5*x+7*y-14*t);
     float wave=sin(15*a+1.35*sin(4*x-3*t+2*y)+.63*sin(9*x+4*t-2*y));
     float small=sin(23*a+.86*sin(7*x-9*t+3*y)+3.2*y-5*t);
     float streak=sin(41*a+1.2*sin(16*a-11*t+5*y)+4.5*y-8*t);
     float shape=.366+.173*wave+.105*small+.039*streak+.157*plume+.07*sin(9*x+4.1*y-10*t);
     // Oil strokes travel with the current. Coordinates remain in the candle tiles.
     float2 uv=i.uv+float2(.011*bend,.025*sin(5*x+4*y-12*t));
     uv=clamp(uv,lerp(float2(.255,.755),float2(.005,.005),core),lerp(float2(.495,.995),float2(.245,.245),core));
     half3 tex=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,uv).rgb;
     half stroke=SAMPLE_TEXTURE2D(_BumpMap,sampler_BumpMap,uv).g-.5;
     float paint=tex.g-.55+.35*stroke;
     float f=shape+.069*paint-y+.132;
     float heat=.09*sin(4*x+3*y+5*t)+.028*sin(10*x+rise)+.015*sin(14*a-7*t);
     f=lerp(f, .665 - y + heat + .195*wave + .112*plume + .07*small + .085*paint,core);
     float foot=smoothstep(-.04,.25,y);
     float top=lerp(1-smoothstep(.86,1.035,y),1.,core);
     float skin=smoothstep(-.085,.038,f)*.75+.25*smoothstep(-.26,.07,f);
     float body=smoothstep(-.14,.15,f-.054+.06*sin(13*a+rise));
     float energy=saturate(.45+1.75*f+.48*paint+.10*plume);
     half3 amber=lerp(half3(1,.26,.035),half3(1,.88,.15),energy);
     amber=lerp(amber,half3(1,1,.61),smoothstep(.205,.448,f+.12*paint));
     half3 light=lerp(half3(.89,.15,.018),half3(1,.69,.135),saturate(.04+energy*.98));
     half3 color=lerp(amber,light,core)*(1+.325*paint);
     float strength=lerp(skin*foot*top,(.145+.855*body)*smoothstep(.008,.28,y)*top,core);
     strength*=smoothstep(.012,lerp(.43,.6,core),i.edge);
     strength*=1-.16*core;
     strength+=.12*core*smoothstep(.33,.67,i.edge)*smoothstep(.5,.8,y);
     return half4(color*strength*lerp(1.115,1.04,core),strength*lerp(.68,.68,core));
   }
   ENDHLSL
  }
 }
}
