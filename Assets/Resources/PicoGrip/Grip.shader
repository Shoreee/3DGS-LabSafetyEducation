Shader "Workshop/Grip"
{
    Properties
    {
        _MainTex ("Controller", 2D) = "white" {}
        _Visibility ("Visibility", Range(0,1)) = 1
    }
    SubShader
    {
        // Composite in front of the splats (BeforeForwardAlpha) and below
        // world-space UI. Resolve the front surface before fading the shell.
        Tags { "Queue"="Transparent-12" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Back
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        half _Visibility;
        struct VertexInput { float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varying {
            float4 position:SV_POSITION;
            float2 uv:TEXCOORD0;
            half3 normal:TEXCOORD1;
            float3 eye:TEXCOORD2;
            UNITY_VERTEX_OUTPUT_STEREO
        };
        Varying vert(VertexInput v)
        {
            UNITY_SETUP_INSTANCE_ID(v);
            Varying o;
            UNITY_INITIALIZE_OUTPUT(Varying,o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.position=UnityObjectToClipPos(v.vertex);
            o.uv=v.uv;
            o.normal=UnityObjectToWorldNormal(v.normal);
            o.eye=UnityWorldSpaceViewDir(mul(unity_ObjectToWorld,v.vertex).xyz);
            return o;
        }
        half4 depth(Varying i):SV_Target { return 0; }
        half4 shade(Varying i):SV_Target
        {
            half3 n=normalize(i.normal), v=normalize(i.eye);
            half3 key=normalize(half3(-.35h,.86h,.32h)+.6h*v);
            half gray=dot(tex2D(_MainTex,i.uv).rgb,half3(.2126h,.7152h,.0722h));
            half diffuse=.62h+.38h*saturate(dot(n,key));
            half edge=pow(1-saturate(dot(n,v)),3);
            half spec=pow(saturate(dot(n,normalize(key+v))),36);
            half value=saturate(gray*diffuse+.11h*edge+.055h*spec);
            return half4(value,value,value,_Visibility);
        }
        ENDCG
        Pass
        {
            ZWrite On ZTest LEqual ColorMask 0
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment depth
            ENDCG
        }
        Pass
        {
            ZWrite Off ZTest Equal Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment shade
            ENDCG
        }
    }
}
