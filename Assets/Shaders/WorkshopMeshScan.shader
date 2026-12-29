Shader "Workshop/Scan surface"
{
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            // Premultiplied white keeps the wave visible over an OpenXR underlay.
            Cull Off ZWrite Off Blend One OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Wave;
            float _Outline;
            struct V {float4 pos:SV_POSITION;float3 world:TEXCOORD0;};
            V vert(float4 p:POSITION) {V o;o.pos=UnityObjectToClipPos(p);o.world=mul(unity_ObjectToWorld,p).xyz;return o;}
            half4 frag(V i):SV_Target
            {
                if (_Outline>.5) return half4(.74,.74,.74,.74);
                float d=abs(distance(i.world,_Wave.xyz)-_Wave.w);
                float band=1-smoothstep(.015,.15,d);
                float3 cell=abs(frac(i.world*24)-.5);
                float grain=1-smoothstep(.08,.20,min(max(cell.x,cell.y),min(max(cell.y,cell.z),max(cell.x,cell.z))));
                float crest = 1-smoothstep(.003,.034,d);
                half a = saturate(.42*crest + band*(.12+.46*grain));
                return half4(a,a,a,a);
            }
            ENDCG
        }
    }
}
