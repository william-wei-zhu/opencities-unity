// Draws every part of a city, in the Universal Render Pipeline and in the built-in one.
// A corner's color has windows in its alpha: 1 on a wall that has them, 0 elsewhere.
Shader "OpenCities/City"
{
    Properties
    {
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _WindowColor ("Windows", Color) = (0.36, 0.43, 0.5, 1)
        _Smoothness ("Smoothness", Range(0, 1)) = 0
        [HideInInspector] _UseVertexColor ("Colors from the shape", Float) = 1
        [HideInInspector] _OffsetFactor ("Offset factor", Float) = 0
        [HideInInspector] _OffsetUnits ("Offset units", Float) = 0
        [HideInInspector] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        PackageRequirements { "com.unity.render-pipelines.universal" }
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]
        Offset [_OffsetFactor], [_OffsetUnits]

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            half4 _WindowColor;
            half _Smoothness;
            half _UseVertexColor;
            float _OffsetFactor;
            float _OffsetUnits;
            float _Cull;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "OpenCitiesWindows.hlsl"

            struct Input { float4 at : POSITION; float3 normal : NORMAL; half4 color : COLOR; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Middle { float4 clip : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; half4 color : COLOR; float2 uv : TEXCOORD2; half fog : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };

            Middle Vert(Input v)
            {
                Middle o = (Middle)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world = TransformObjectToWorld(v.at.xyz);
                o.clip = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(v.normal);
                half3 own = v.color.rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                own = SRGBToLinear(own);
                #endif
                o.color = _UseVertexColor > 0.5 ? half4(own, v.color.a) : half4(1, 1, 1, 0);
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Middle i, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half pane = Pane(i.uv) * i.color.a;
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = lerp(_BaseColor.rgb * i.color.rgb, _WindowColor.rgb * _BaseColor.rgb, pane);
                surface.smoothness = lerp(_Smoothness, 0.75, pane);
                surface.occlusion = 1;
                surface.alpha = 1;
                InputData light = (InputData)0;
                light.positionWS = i.world;
                light.positionCS = i.clip;
                light.normalWS = normalize(i.normal) * (front ? 1 : -1);
                light.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.world);
                light.shadowCoord = TransformWorldToShadowCoord(i.world);
                light.fogCoord = i.fog;
                light.bakedGI = SampleSH(light.normalWS);
                light.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.clip);
                light.shadowMask = half4(1, 1, 1, 1);
                half4 color = UniversalFragmentPBR(light, surface);
                color.rgb = MixFog(color.rgb, i.fog);
                return half4(color.rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;
            struct Input { float4 at : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            float4 Vert(Input v) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 world = TransformObjectToWorld(v.at.xyz), normal = TransformObjectToWorldNormal(v.normal);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 toward = normalize(_LightPosition - world);
                #else
                float3 toward = _LightDirection;
                #endif
                float4 clip = TransformWorldToHClip(ApplyShadowBias(world, normal, toward));
                #if UNITY_REVERSED_Z
                clip.z = min(clip.z, UNITY_NEAR_CLIP_VALUE);
                #else
                clip.z = max(clip.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                return clip;
            }
            half4 Frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            struct Input { float4 at : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Middle { float4 clip : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            Middle Vert(Input v)
            {
                Middle o = (Middle)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.clip = TransformObjectToHClip(v.at.xyz);
                return o;
            }
            half Frag(Middle i) : SV_Target { return i.clip.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            struct Input { float4 at : POSITION; float3 normal : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Middle { float4 clip : SV_POSITION; float3 normal : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Middle Vert(Input v)
            {
                Middle o = (Middle)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.clip = TransformObjectToHClip(v.at.xyz);
                o.normal = TransformObjectToWorldNormal(v.normal);
                return o;
            }
            half4 Frag(Middle i, bool front : SV_IsFrontFace) : SV_Target { return half4(normalize(i.normal) * (front ? 1 : -1), 0); }
            ENDHLSL
        }
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull [_Cull]
        Offset [_OffsetFactor], [_OffsetUnits]

        CGPROGRAM
        #pragma surface Surf Standard fullforwardshadows addshadow vertex:Vert
        #pragma target 3.0
        #include "OpenCitiesWindows.hlsl"
        fixed4 _BaseColor;
        fixed4 _WindowColor;
        half _Smoothness;
        half _UseVertexColor;
        struct Input { float2 windows; half4 tone; };

        void Vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            half3 own = v.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
            own = GammaToLinearSpace(own);
            #endif
            o.tone = _UseVertexColor > 0.5 ? half4(own, v.color.a) : half4(1, 1, 1, 0);
            o.windows = v.texcoord.xy;
        }

        void Surf(Input i, inout SurfaceOutputStandard o)
        {
            half pane = Pane(i.windows) * i.tone.a;
            o.Albedo = lerp(_BaseColor.rgb * i.tone.rgb, _WindowColor.rgb * _BaseColor.rgb, pane);
            o.Smoothness = lerp(_Smoothness, 0.75, pane);
            o.Metallic = 0;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
