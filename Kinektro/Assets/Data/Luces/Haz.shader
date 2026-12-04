Shader "Kinektro/Haz de foco"
{
    Properties
    {
        _BeamColor ("Color y opacidad", Color) = (1, 1, 1, 0.12)
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off
            Cull Front
            Blend SrcAlpha One
            ColorMask RGB

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _BeamColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half distancia : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs posicion = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posicion.positionCS;
                output.positionWS = posicion.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.distancia = input.positionOS.z;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 vista = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half borde = saturate(abs(dot(normalize(input.normalWS), vista)));
                half longitud = smoothstep(0, 0.045, input.distancia) * (1 - smoothstep(0.25, 1, input.distancia));
                return half4(_BeamColor.rgb, _BeamColor.a * borde * longitud);
            }
            ENDHLSL
        }
    }
}
