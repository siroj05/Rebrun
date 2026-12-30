using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Rts.Ui
{
    /// <summary>One daylight look: sun, sky fill, haze and grading.</summary>
    internal struct Daylight
    {
        public string Name;
        public float SunPitch, SunYaw, SunIntensity, ShadowStrength;
        public Color Sun, Sky, Horizon, Ground, Haze;
        public float Exposure, Contrast, Saturation, Temperature, Bloom;
        // Haze starts / ends this many orthographic half-heights beyond the focus.
        public float HazeStart, HazeEnd;
        // The landscape of Battlefield.cs may take a stronger sun (an intensity, 0 = SunIntensity) and sky (a factor, 0 = 1) than units.
        public float LandSun, LandSky;

        // The look before 2026-12-08 (first "Sanctuary: Shattered Sun" pass).
        internal static readonly Daylight Clean = new()
        {
            Name = "clean", SunPitch = 52f, SunYaw = 135f, SunIntensity = 2.35f, ShadowStrength = .82f,
            Sun = new Color(1f, .96f, .89f), Sky = new Color(.52f, .62f, .78f), Horizon = new Color(.45f, .49f, .53f),
            Ground = new Color(.31f, .29f, .26f), Haze = new Color(.70f, .79f, .88f),
            Exposure = .12f, Contrast = 8f, Saturation = 14f, Temperature = -4f, Bloom = .45f, HazeStart = 1.2f, HazeEnd = 7f,
        };

        // Default since 2026-12-08: high-key daylight in the style of "Sanctuary: Shattered Sun" (bright olive
        // fields, a sun at ~42 deg with long shadows, cool sky fill, light blue haze). Picked from the look
        // stage of MapEditorCheck against Steam screenshots of that game.
        internal static readonly Daylight Sanctuary = new()
        {
            Name = "sanctuary", SunPitch = 42f, SunYaw = 140f, SunIntensity = 2.6f, ShadowStrength = .85f,
            Sun = new Color(1f, .95f, .86f), Sky = new Color(.50f, .64f, .86f), Horizon = new Color(.55f, .60f, .66f),
            Ground = new Color(.34f, .31f, .26f), Haze = new Color(.74f, .82f, .92f),
            Exposure = .2f, Contrast = 28f, Saturation = -2f, Temperature = 0f, Bloom = .35f, HazeStart = .9f, HazeEnd = 5f,
        };

        // Cinder Reach (user 2026-12-29: the mood of Company of Heroes 2): a low sun under a pale autumn sky, long shadows, muted colours
        // and smoke in the air. The sun stands in the south-west, so that the fronts of the houses that face the camera are lit.
        internal static readonly Daylight Autumn = new()
        {
            Name = "autumn", SunPitch = 33f, SunYaw = 58f, SunIntensity = 2.3f, LandSun = 3.2f, LandSky = 1.25f, ShadowStrength = .88f,
            Sun = new Color(1f, .91f, .78f), Sky = new Color(.497f, .551f, .623f), Horizon = new Color(.479f, .488f, .497f),
            Ground = new Color(.280f, .253f, .217f), Haze = new Color(.70f, .71f, .70f),
            Exposure = .28f, Contrast = 24f, Saturation = -8f, Temperature = 3f, Bloom = .35f, HazeStart = .55f, HazeEnd = 4.2f,
        };

        internal static Daylight Of(string mapKey) => mapKey == MapKit.CinderReachKey ? Autumn : Sanctuary;
    }

    /// <summary>
    /// Daylight for the orthographic RTS camera of matches and the map editor (default look of the game):
    /// sun, sky fill, shadows that reach the whole view at any zoom, MSAA and grading.
    /// Press G in Play Mode to compare with the scene's own settings. The FPS readout shows both.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    internal sealed class RtsGraphics : MonoBehaviour
    {
        internal static Daylight Look = Daylight.Sanctuary;

        private Camera view;
        private UniversalRenderPipelineAsset pipeline;
        private Light sun;
        private Camera sceneCamera;
        private Volume volume;
        private VolumeProfile profile;
        private bool tuned;
        private float fps, fpsTimer;
        private int fpsFrames;

        // Original state, restored when tuning is turned off or the match ends.
        private float shadowDistance;
        private int msaa, shadowResolution;
        private Quaternion sunRotation;
        private Color sunColor, ambientSky, ambientEquator, ambientGround, background;
        private float sunIntensity, sunShadowStrength;
        private AmbientMode ambientMode;
        private bool fog, sceneCameraEnabled;
        private FogMode fogMode;
        private Color fogColor;
        private float fogStart, fogEnd;

        private void Awake()
        {
            view = GetComponent<Camera>();
            pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            sun = RenderSettings.sun;
            if (sun == null)
                foreach (var light in FindObjectsByType<Light>())
                    if (light.type == LightType.Directional) { sun = light; break; }
            foreach (var camera in Camera.allCameras)
                if (camera != view && camera.targetTexture == null) { sceneCamera = camera; break; }

            if (pipeline != null)
                (shadowDistance, msaa, shadowResolution) =
                    (pipeline.shadowDistance, pipeline.msaaSampleCount, pipeline.mainLightShadowmapResolution);
            if (sun != null)
                (sunRotation, sunColor, sunIntensity, sunShadowStrength) =
                    (sun.transform.rotation, sun.color, sun.intensity, sun.shadowStrength);
            (ambientMode, ambientSky, ambientEquator, ambientGround) = (RenderSettings.ambientMode,
                RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor);
            (fog, fogMode, fogColor, fogStart, fogEnd) = (RenderSettings.fog, RenderSettings.fogMode,
                RenderSettings.fogColor, RenderSettings.fogStartDistance, RenderSettings.fogEndDistance);
            background = view.backgroundColor;
            sceneCameraEnabled = sceneCamera != null && sceneCamera.enabled;

            var data = view.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.None;
            view.allowMSAA = true;
            view.allowHDR = true;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var host = new GameObject("RTS graphics volume");
            host.transform.SetParent(transform, false);
            volume = host.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50;
            volume.sharedProfile = profile;
            SetTuned(true);
        }

        // Grading of a look into a volume profile.
        internal static void Grade(VolumeProfile target, in Daylight look)
        {
            T Get<T>() where T : VolumeComponent => target.TryGet<T>(out var c) ? c : target.Add<T>(true);
            var tone = Get<Tonemapping>();
            tone.active = true;
            tone.mode.Override(TonemappingMode.Neutral);
            var color = Get<ColorAdjustments>();
            color.active = true;
            color.postExposure.Override(look.Exposure);
            color.contrast.Override(look.Contrast);
            color.saturation.Override(look.Saturation);
            color.colorFilter.overrideState = false;
            color.hueShift.overrideState = false;
            var balance = Get<WhiteBalance>();
            balance.active = true;
            balance.temperature.Override(look.Temperature);
            balance.tint.Override(0f);
            var bloom = Get<Bloom>();
            bloom.active = true;
            bloom.threshold.Override(1.05f);
            bloom.intensity.Override(look.Bloom);
            bloom.scatter.Override(.55f);
            bloom.clamp.Override(600f);     // above every flame; one broken pixel must not turn half the screen white
            bloom.tint.overrideState = false;
            bloom.dirtTexture.overrideState = false;
            bloom.dirtIntensity.overrideState = false;
            // Vignette and motion blur do not suit a panning RTS camera.
            Get<Vignette>().intensity.Override(0f);
            Get<MotionBlur>().intensity.Override(0f);
        }

        // Sun, sky fill and haze colour of a look.
        internal static void Illuminate(Light target, in Daylight look)
        {
            if (target != null)
            {
                target.transform.rotation = Quaternion.Euler(look.SunPitch, look.SunYaw, 0f);
                target.color = look.Sun;
                target.intensity = look.SunIntensity;
                target.shadowStrength = look.ShadowStrength;
                target.shadows = LightShadows.Soft;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = look.Sky;
            RenderSettings.ambientEquatorColor = look.Horizon;
            RenderSettings.ambientGroundColor = look.Ground;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = look.Haze;
        }

        internal void Apply(in Daylight look)
        {
            Look = look;
            if (tuned) SetTuned(true);
        }

        private void SetTuned(bool value)
        {
            tuned = value;
            if (volume != null) volume.enabled = value;
            // The match camera clears and covers the whole screen, so the scene camera is wasted work.
            if (sceneCamera != null) sceneCamera.enabled = !value && sceneCameraEnabled;
            if (pipeline != null)
            {
                pipeline.msaaSampleCount = value ? 4 : msaa;
                pipeline.mainLightShadowmapResolution = value ? 4096 : shadowResolution;
                if (!value) pipeline.shadowDistance = shadowDistance;
            }
            if (value)
            {
                Grade(profile, Look);
                Illuminate(sun, Look);
                view.backgroundColor = Look.Haze * .82f;
                return;
            }
            if (sun != null)
                (sun.transform.rotation, sun.color, sun.intensity, sun.shadowStrength) =
                    (sunRotation, sunColor, sunIntensity, sunShadowStrength);
            (RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor,
                RenderSettings.ambientGroundColor) = (ambientMode, ambientSky, ambientEquator, ambientGround);
            (RenderSettings.fog, RenderSettings.fogMode, RenderSettings.fogColor, RenderSettings.fogStartDistance,
                RenderSettings.fogEndDistance) = (fog, fogMode, fogColor, fogStart, fogEnd);
            view.backgroundColor = background;
        }

        private void LateUpdate()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f4Key.wasPressedThisFrame) SetTuned(!tuned);
            if (keyboard != null && keyboard.f3Key.wasPressedThisFrame) showInfo = !showInfo;

            fpsFrames++;
            fpsTimer += Time.unscaledDeltaTime;
            if (fpsTimer >= .5f) (fps, fpsFrames, fpsTimer) = (fpsFrames / fpsTimer, 0, 0f);

            if (!tuned) return;
            // Orthographic RTS view: the camera sits far behind its focus, so a fixed shadow
            // distance either misses the whole view or wastes resolution. Fit it to the view.
            float scale = view.orthographicSize;
            float pitch = Mathf.Max(10f, transform.eulerAngles.x);
            // Perspective match camera: orthographicSize carries the half view height at the focus.
            float back = view.orthographic ? scale * Mathf.Max(1.95f, 1.1f / Mathf.Sin(pitch * Mathf.Deg2Rad))
                : scale / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad);
            // A close perspective view leans towards the horizon and sees far past its focus, so shadows and
            // haze keep a floor in metres instead of shrinking with the zoom.
            bool perspective = !view.orthographic;
            float reach = Mathf.Max(scale * view.aspect * 1.6f, perspective ? 90f : 0f);
            if (pipeline != null) pipeline.shadowDistance = back + reach;
            // Haze only touches the far edge of low, wide views.
            RenderSettings.fogStartDistance = back + Mathf.Max(scale * Look.HazeStart, perspective ? 220f : 0f);
            RenderSettings.fogEndDistance = back + Mathf.Max(scale * Look.HazeEnd, perspective ? 1100f : 0f);
        }

        // Debug line (look, fps, resolution): hidden like the v3 HUD, F3 shows it.
        private bool showInfo;

        private void OnGUI()
        {
            if (!showInfo) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 13 };
            style.normal.textColor = Color.white;
            GUI.Label(new Rect(12, Screen.height - 26, 420, 22),
                $"Graphics: {(tuned ? Look.Name : "scene")} [F4]   {fps:0} fps   {Screen.width}×{Screen.height}", style);
        }

        private void OnDestroy()
        {
            SetTuned(false);
            if (profile != null) Destroy(profile);
        }
    }
}
