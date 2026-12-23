using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Rts.Ui
{
    /// <summary>
    /// Order feedback of the Faction II match, in the style of the Galangan path test: an expanding ring and
    /// diamond where the order was given, and a dashed arrow from the selected units to that point.
    /// Blue for move, amber for attack. Sizes are in screen pixels, so it reads the same at any zoom.
    /// </summary>
    internal sealed class OrderFeedback : MonoBehaviour
    {
        private const float PingSeconds = .65f;
        private const float BearingSeconds = 2f;
        internal static readonly Color MoveBlue = new(.45f, .85f, 1f);
        internal static readonly Color FightAmber = new(1f, .62f, .18f);

        private readonly List<UnityEngine.Object> assets = new();
        private GalanganPathTest terrain;
        private Func<Vector3?> selectionCentre;
        private Transform ping;
        private LineRenderer ring, core, bearing, tip;
        private float pingAt = -10f, bearingAt = -10f;
        private bool attack;

        private Color OrderColor => attack ? FightAmber : MoveBlue;

        internal static OrderFeedback Attach(GalanganPathTest terrain, Func<Vector3?> selectionCentre)
        {
            var feedback = terrain.gameObject.AddComponent<OrderFeedback>();
            feedback.terrain = terrain;
            feedback.selectionCentre = selectionCentre;
            feedback.Build();
            return feedback;
        }

        internal void Show(Vector3 point, bool attackOrder)
        {
            GameAudio.Ui(attackOrder ? "ui_serang" : "ui_jalan");
            attack = attackOrder;
            ping.position = OnGround(point);
            ping.gameObject.SetActive(true);
            pingAt = bearingAt = Time.unscaledTime;
            LateUpdate();
        }

        internal void Clear()
        {
            ping.gameObject.SetActive(false);
            bearing.enabled = tip.enabled = false;
            bearingAt = -10f;
        }

        private void Build()
        {
            var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var material = new Material(shader) { name = "Order feedback" };
            assets.Add(material);
            ping = new GameObject("Order ping").transform;
            ping.SetParent(transform, false);
            ring = Line(ping, "Ring", 40, true, material);
            core = Line(ping, "Click point", 4, true, material);
            ping.gameObject.SetActive(false);

            var dash = new Texture2D(32, 1, TextureFormat.RGBA32, false)
            {
                name = "Order dash", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
            };
            var texels = new Color32[32];
            for (int i = 0; i < texels.Length; i++)
                texels[i] = new Color32(255, 255, 255, i > 1 && i < 19 ? (byte)255 : (byte)0);
            dash.SetPixels32(texels);
            dash.Apply(false, true);
            assets.Add(dash);
            var dashed = new Material(material) { name = "Order dash", mainTexture = dash };
            assets.Add(dashed);
            bearing = Line(transform, "Order direction", 2, false, dashed);
            bearing.useWorldSpace = true;
            bearing.textureMode = LineTextureMode.Tile;
            tip = Line(transform, "Order arrowhead", 3, false, material);
            tip.useWorldSpace = true;
            Clear();
        }

        private static LineRenderer Line(Transform parent, string name, int points, bool loop, Material material)
        {
            var item = new GameObject(name);
            item.transform.SetParent(parent, false);
            var line = item.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.useWorldSpace = false;
            line.loop = loop;
            line.positionCount = points;
            line.numCapVertices = 2;
            line.numCornerVertices = 2;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private Vector3 OnGround(Vector3 point)
        {
            point.y = terrain.SurfaceHeight(point) + .25f;
            return point;
        }

        private static Color Alpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        private static void Tint(LineRenderer line, Color color, float width)
        {
            line.startColor = line.endColor = color;
            line.widthMultiplier = width;
        }

        private void LateUpdate()
        {
            var view = terrain.View;
            if (view == null) return;
            float now = Time.unscaledTime;
            float metersPerPixel = 2f * view.orthographicSize / Mathf.Max(1, view.pixelHeight);

            if (ping.gameObject.activeSelf)
            {
                float t = (now - pingAt) / PingSeconds;
                if (t >= 1f) ping.gameObject.SetActive(false);
                else
                {
                    float radius = Mathf.Lerp(12f, 38f, Mathf.SmoothStep(0f, 1f, t)) * metersPerPixel;
                    for (int j = 0; j < ring.positionCount; j++)
                    {
                        float angle = j * 2f * Mathf.PI / ring.positionCount;
                        var local = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                        local.y = terrain.SurfaceHeight(ping.position + local) + .25f - ping.position.y;
                        ring.SetPosition(j, local);
                    }
                    Tint(ring, Alpha(OrderColor, .95f * (1f - t * t)), 3.5f * metersPerPixel);
                    float size = 9f * metersPerPixel;
                    core.SetPosition(0, Vector3.forward * size);
                    core.SetPosition(1, Vector3.right * size);
                    core.SetPosition(2, Vector3.back * size);
                    core.SetPosition(3, Vector3.left * size);
                    Tint(core, Alpha(OrderColor, 1f - t * t), 3f * metersPerPixel);
                }
            }
            DrawBearing(now, metersPerPixel);
        }

        private void DrawBearing(float now, float metersPerPixel)
        {
            float age = now - bearingAt;
            var centre = selectionCentre?.Invoke();
            if (age >= BearingSeconds || centre == null)
            {
                bearing.enabled = tip.enabled = false;
                return;
            }
            Vector3 target = ping.position;
            Vector3 heading = target - centre.Value;
            heading.y = 0f;
            float length = heading.magnitude;
            if (length < 24f * metersPerPixel)
            {
                bearing.enabled = tip.enabled = false;
                return;
            }
            heading /= length;
            Vector3 start = centre.Value + heading * (7f * metersPerPixel);
            Vector3 end = target - heading * (7f * metersPerPixel);
            float opacity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.38f, BearingSeconds, age));
            int points = Mathf.Max(2, Mathf.CeilToInt(length / 3f));
            bearing.positionCount = points;
            for (int i = 0; i < points; i++)
                bearing.SetPosition(i, OnGround(Vector3.Lerp(start, end, i / (float)(points - 1))));
            bearing.textureScale = new Vector2(1f / (20f * metersPerPixel), 1f);
            bearing.widthMultiplier = 3.5f * metersPerPixel;
            bearing.startColor = Alpha(OrderColor, opacity * .7f);
            bearing.endColor = Alpha(OrderColor, opacity);
            bearing.enabled = true;

            Vector3 back = end - heading * (16f * metersPerPixel);
            Vector3 wing = Vector3.Cross(Vector3.up, heading) * (10f * metersPerPixel);
            tip.SetPosition(0, OnGround(back - wing));
            tip.SetPosition(1, OnGround(end));
            tip.SetPosition(2, OnGround(back + wing));
            Tint(tip, Alpha(OrderColor, opacity), 3.5f * metersPerPixel);
            tip.enabled = true;
        }

        private void OnDestroy()
        {
            foreach (var item in assets) Destroy(item);
            assets.Clear();
        }
    }
}
