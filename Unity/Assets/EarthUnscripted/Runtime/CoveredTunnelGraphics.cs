using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace EarthUnscripted
{
    // A reserved volume-only layer isolates the drive camera while keeping its
    // real positional volume anchor, so other local environment volumes survive.
    public sealed class CoveredTunnelGraphics : MonoBehaviour
    {
        static readonly int AmbientSuppression = Shader.PropertyToID("_EarthUnscriptedCoveredAmbientSuppression");
        const int VolumeLayer = 31; // Reserved volume layer; excluded from all other HD cameras.
        public const int VolumeMask = 1 << VolumeLayer;
        const float BoreExposure = 4, ExposureSpeed = 5;
        public Camera BoundCamera => boundCamera;
        public bool InsideLitBore { get; private set; }
        public float CurrentExposure { get; private set; }
        public int CoveredRenderBindings { get; private set; }
        public int CoveredRenderResets { get; private set; }
        Camera boundCamera;
        HDAdditionalCameraData cameraData;
        GameSession boundSession;
        TunnelLightingController lighting;
        GameObject anchorObject;
        Volume localVolume;
        VolumeProfile profile;
        Exposure exposure;
        GlobalIllumination gi;
        LayerMask savedVolumeMask;
        bool anchorOwned, volumeMaskOwned, frameOwned;
        FrameSettingsOverrideMask savedFrameMask;
        bool savedCustomSettings, savedSky, savedSkyMask, savedPass, savedPassMask;
        BindAmbientPass beginPass, endPass;

        sealed class BindAmbientPass : CustomPass
        {
            readonly CoveredTunnelGraphics owner;
            readonly bool reset;
            public BindAmbientPass(CoveredTunnelGraphics owner, bool reset)
            {
                this.owner = owner; this.reset = reset;
                name = reset ? "Restore covered ambient" : "Bind covered ambient";
                targetColorBuffer = TargetBuffer.None; targetDepthBuffer = TargetBuffer.None;
            }
            protected override void Execute(CustomPassContext ctx)
            {
                // HDRP prepares camera requests before executing them. A CPU
                // begin/endCameraRendering global therefore has the wrong lifetime.
                bool covered=!reset && owner && owner.InsideLitBore && ctx.hdCamera.camera == owner.boundCamera;
                ctx.cmd.SetGlobalFloat(AmbientSuppression,covered?1:0);
                if(owner&&ctx.hdCamera.camera==owner.boundCamera)
                {if(covered)owner.CoveredRenderBindings++;else if(reset)owner.CoveredRenderResets++;}
            }
        }

        void OnEnable(){Shader.SetGlobalFloat(AmbientSuppression,0);}
        void EnsurePasses()
        {
            if(beginPass!=null)return;
            beginPass = new BindAmbientPass(this, false); endPass = new BindAmbientPass(this, true);
            CustomPassVolume.RegisterGlobalCustomPass(CustomPassInjectionPoint.BeforeRendering, beginPass);
            CustomPassVolume.RegisterGlobalCustomPass(CustomPassInjectionPoint.AfterPostProcess, endPass);
        }
        void RemovePasses()
        {
            if(beginPass==null&&endPass==null)return;
            // Outside a lit bore there is no owned shader work. In particular,
            // do not keep HDRP custom-pass render-graph work alive for outdoor
            // driving. The previous rendered frame already queued its reset.
            Shader.SetGlobalFloat(AmbientSuppression,0);
            if(beginPass!=null)CustomPassVolume.UnregisterGlobalCustomPass(beginPass);
            if(endPass!=null)CustomPassVolume.UnregisterGlobalCustomPass(endPass);
            beginPass=endPass=null;
        }

        public void UpdateFor(GameSession session, float outdoorEV)
        {
            Camera actual = session && session.BootReady && session.View
                ? session.View.GetComponent<Camera>() : null;
            if (!GameGraphics.HighDefinition || !isActiveAndEnabled || !actual || !actual.isActiveAndEnabled ||
                actual.cameraType != CameraType.Game || actual.GetComponentInParent<SessionBootClearingCamera>())
            { ReleaseCamera(); return; }
            if (actual != boundCamera || session != boundSession)
            {
                ReleaseCamera(); boundCamera = actual; boundSession = session;
                cameraData = actual.GetComponent<HDAdditionalCameraData>();
                lighting = session.GetComponent<TunnelLightingController>();
                CurrentExposure = outdoorEV;
            }
            if (!cameraData) { ReleaseCamera(); return; }
            // The controller owns revision, geometry, shelter and exact fitted
            // occupancy validation. Never infer this state from the lamp pool.
            InsideLitBore = session.Car && lighting && lighting.IsInsideSameLitBore(
                session.Car.Body.position, actual.transform.position);
            if (InsideLitBore)
            {
                EnsurePasses(); EnsureVolume(); OwnAnchor(); OwnFrameSettings();
            }
            else {RestoreFrameSettings();RemovePasses();}
            if (!anchorOwned) { CurrentExposure = outdoorEV; return; }
            OwnAnchor();
            CurrentExposure = Mathf.MoveTowards(CurrentExposure, InsideLitBore ? BoreExposure : outdoorEV,
                Time.unscaledDeltaTime * ExposureSpeed);
            exposure.fixedExposure.Override(CurrentExposure);
            gi.active = InsideLitBore;
            localVolume.enabled = true;
            if (!InsideLitBore && Mathf.Approximately(CurrentExposure, outdoorEV)) RestoreAnchor();
        }

        void EnsureVolume()
        {
            if (localVolume) return;
            anchorObject = new GameObject("Covered bore camera volume anchor");
            anchorObject.transform.SetParent(transform, false);
            anchorObject.layer = VolumeLayer;
            var trigger = anchorObject.AddComponent<BoxCollider>(); trigger.isTrigger = true; trigger.size = Vector3.one;
            // The volume trigger is not a gameplay collider or raycast target.
            trigger.excludeLayers=~0;
            localVolume = anchorObject.AddComponent<Volume>();
            localVolume.isGlobal = false; localVolume.priority = 100; localVolume.blendDistance = 0;
            profile = ScriptableObject.CreateInstance<VolumeProfile>(); localVolume.sharedProfile = profile;
            exposure = profile.Add<Exposure>(true); exposure.mode.Override(ExposureMode.Fixed);
            gi = profile.Add<GlobalIllumination>(false);
            gi.rayMiss.Override(RayMarchingFallbackHierarchy.ReflectionProbes);
            // ProjectSharedBetaBuild currently uses legacy probes without baked
            // local diffuse assets. Future baked local probes/APV need a selective
            // diffuse path instead of suppressing all transparent baked GI here.
        }

        void OwnAnchor()
        {
            anchorObject.transform.position=(cameraData.volumeAnchorOverride?cameraData.volumeAnchorOverride:boundCamera.transform).position;
            if(!anchorOwned){savedVolumeMask=cameraData.volumeLayerMask;volumeMaskOwned=(savedVolumeMask.value&VolumeMask)==0;anchorOwned=true;}
            // The graphics service refreshes camera masks periodically. Reapply
            // only our reserved bit while this camera owns the local adaptation.
            cameraData.volumeLayerMask=cameraData.volumeLayerMask.value|VolumeMask;
        }
        void RestoreAnchor()
        {
            if (cameraData && anchorOwned)
            {
                // Restore just the bit we added; retain unrelated concurrent changes.
                if (volumeMaskOwned && (cameraData.volumeLayerMask.value & (1 << VolumeLayer)) != 0)
                    cameraData.volumeLayerMask = cameraData.volumeLayerMask.value & ~(1 << VolumeLayer);
            }
            anchorOwned = volumeMaskOwned = false;
            if (localVolume) localVolume.enabled = false;
        }
        void OwnFrameSettings()
        {
            if (frameOwned) return;
            savedCustomSettings = cameraData.customRenderingSettings;
            savedFrameMask = cameraData.renderingPathCustomFrameSettingsOverrideMask;
            savedSky = cameraData.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SkyReflection);
            savedSkyMask = cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection];
            savedPass = cameraData.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.CustomPass);
            savedPassMask = cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.CustomPass];
            cameraData.customRenderingSettings = true;
            cameraData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SkyReflection, false);
            cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection] = true;
            cameraData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.CustomPass, true);
            cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.CustomPass] = true;
            frameOwned = true;
        }
        void RestoreFrameSettings()
        {
            if (cameraData && frameOwned)
            {
                if (!cameraData.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.SkyReflection))
                    cameraData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.SkyReflection, savedSky);
                if (cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection])
                    cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.SkyReflection] = savedSkyMask;
                if (cameraData.renderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.CustomPass))
                    cameraData.renderingPathCustomFrameSettings.SetEnabled(FrameSettingsField.CustomPass, savedPass);
                if (cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.CustomPass])
                    cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.CustomPass] = savedPassMask;
                // customRenderingSettings may have acquired other owners while
                // participating. Never turn their unrelated frame overrides off.
                if (!savedCustomSettings && cameraData.customRenderingSettings &&
                    cameraData.renderingPathCustomFrameSettingsOverrideMask.mask == savedFrameMask.mask)
                    cameraData.customRenderingSettings = false;
            }
            frameOwned = false;
        }
        void ReleaseCamera()
        {
            InsideLitBore = false; RestoreFrameSettings(); RestoreAnchor();RemovePasses();
            boundCamera = null; cameraData = null; boundSession = null; lighting = null;
            Shader.SetGlobalFloat(AmbientSuppression, 0);
        }
        void OnDisable()
        {
            ReleaseCamera();
            RemovePasses();
        }
        void OnDestroy()
        {
            OnDisable();
            if (profile) Destroy(profile);
            if (anchorObject) Destroy(anchorObject);
        }
    }
}
