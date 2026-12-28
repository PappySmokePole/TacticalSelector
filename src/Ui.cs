using System;
using System.Collections.Generic;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using UnityEngine;

namespace TacticalSelector;

/// <summary>IMGUI renderer for the selector: radial cards with item icons.</summary>
internal static class Ui
{
    // palette
    private static readonly Color Accent = new Color(0.80f, 0.72f, 0.47f);      // tarkov tan
    private static readonly Color CardFill = new Color(0.075f, 0.08f, 0.08f, 0.92f);
    private static readonly Color CardHeader = new Color(0.11f, 0.115f, 0.11f, 0.95f);
    private static readonly Color CardEdge = new Color(1f, 1f, 1f, 0.10f);
    private static readonly Color IconWell = new Color(0f, 0f, 0f, 0.35f);
    private static readonly Color OnColor = new Color(0.46f, 0.86f, 0.42f);
    private static readonly Color OffColor = new Color(0.55f, 0.55f, 0.53f);
    private static readonly Color TextMain = new Color(0.93f, 0.92f, 0.88f);
    private static readonly Color TextDim = new Color(0.62f, 0.61f, 0.57f);

    private static Texture2D _round, _roundEdge, _disc, _ring, _glow, _px;
    private static GUIStyle _roundStyle, _roundEdgeStyle;
    private static GUIStyle _title, _type, _status, _hint, _hub, _small;
    private static float _stylesScale = -1f;
    private static Font _fontBold, _fontRegular;
    private static bool _fontSearched;
    private static float _openTime;
    private static readonly float[] _hoverAnim = new float[16];

    // Card icons. The game's icon cache (ItemIconCreator) is keyed by item hash only and
    // ignores the requested size, and it saves what it renders to disk. Asking it for a 2x
    // icon (2.0.0 did) puts that 2x picture in the stash for the same item, so here the
    // game's normal 1x icon is only borrowed, and the sharp 2x card picture is rendered
    // privately with GetItemSpriteAsync, which never touches the shared cache.
    private sealed class CardIcon
    {
        public ItemIcon Shared;
        public Il2CppSystem.Threading.Tasks.Task<Sprite> Pending;
        public Sprite Sharp;
    }

    private static readonly Dictionary<string, CardIcon> _icons = new Dictionary<string, CardIcon>();

    internal static void OnOpen()
    {
        _openTime = Time.unscaledTime;
        Array.Clear(_hoverAnim, 0, _hoverAnim.Length);
        if (_icons.Count > 64) ClearIcons();
        foreach (DeviceEntry d in Selector.Devices) GetIcon(d);
    }

    private static void ClearIcons()
    {
        foreach (CardIcon c in _icons.Values)
        {
            // only our own renders; the shared icon belongs to the game's cache
            if (c.Sharp == null) continue;
            if (c.Sharp.texture != null) UnityEngine.Object.Destroy(c.Sharp.texture);
            UnityEngine.Object.Destroy(c.Sharp);
        }
        _icons.Clear();
    }

    private static Sprite GetIcon(DeviceEntry d)
    {
        if (d.Item == null) return null;
        if (!_icons.TryGetValue(d.Id, out CardIcon c))
        {
            c = new CardIcon();
            try { c.Shared = ItemViewFactory.LoadItemIcon(d.Item); }
            catch (Exception e) { Plugin.Log.LogWarning($"icon load failed for {d.Name}: {e.Message}"); }
            try { c.Pending = ItemViewFactory.GetItemSpriteAsync(d.Item, 2); }
            catch (Exception e) { Plugin.Log.LogWarning($"icon render failed for {d.Name}: {e.Message}"); }
            _icons[d.Id] = c;
        }
        if (c.Pending != null && c.Pending.IsCompleted)
        {
            if (!c.Pending.IsFaulted && !c.Pending.IsCanceled) c.Sharp = c.Pending.Result;
            c.Pending = null;
        }
        return c.Sharp != null ? c.Sharp : c.Shared?.Sprite;
    }

    // ---------------- textures ----------------

    private static Texture2D MakeTex(int w, int h, Func<float, float, float> alpha)
    {
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            px[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha(x + 0.5f, y + 0.5f)));
        t.SetPixels(px);
        t.Apply();
        return t;
    }

    // signed distance to a rounded rect centred in a size x size texture
    private static float RoundSd(float x, float y, float size, float r)
    {
        float hx = size / 2f, hy = size / 2f;
        float qx = Mathf.Abs(x - hx) - (hx - r);
        float qy = Mathf.Abs(y - hy) - (hy - r);
        float outside = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude;
        return outside + Mathf.Min(Mathf.Max(qx, qy), 0) - r;
    }

    private static void EnsureTextures()
    {
        if (_round != null) return;
        const int S = 48;
        const float R = 10f;
        _round = MakeTex(S, S, (x, y) => 0.5f - RoundSd(x, y, S, R));
        _roundEdge = MakeTex(S, S, (x, y) =>
        {
            float d = RoundSd(x, y, S, R);
            return Mathf.Min(0.5f - d, d + 2.5f);
        });
        const int C = 128;
        _disc = MakeTex(C, C, (x, y) => C / 2f - new Vector2(x - C / 2f, y - C / 2f).magnitude);
        _ring = MakeTex(C, C, (x, y) =>
        {
            float d = new Vector2(x - C / 2f, y - C / 2f).magnitude;
            return Mathf.Min(C / 2f - d, d - (C / 2f - 3f));
        });
        const int G = 256;
        _glow = MakeTex(G, G, (x, y) =>
        {
            float d = new Vector2(x - G / 2f, y - G / 2f).magnitude / (G / 2f);
            float a = 1f - Mathf.Clamp01(d);
            return a * a;
        });
        _px = MakeTex(1, 1, (x, y) => 1f);

        _roundStyle = new GUIStyle { border = new RectOffset(12, 12, 12, 12) };
        _roundStyle.normal.background = _round;
        _roundEdgeStyle = new GUIStyle { border = new RectOffset(12, 12, 12, 12) };
        _roundEdgeStyle.normal.background = _roundEdge;
    }

    private static void FindFonts()
    {
        if (_fontSearched) return;
        _fontSearched = true;
        try
        {
            foreach (Font f in Resources.FindObjectsOfTypeAll<Font>())
            {
                if (f == null) continue;
                string n = f.name.ToLowerInvariant();
                if (!n.Contains("bender")) continue;
                if (n.Contains("bold") && _fontBold == null) _fontBold = f;
                else if (!n.Contains("bold") && !n.Contains("light") && _fontRegular == null) _fontRegular = f;
            }
        }
        catch { /* fall back to default font */ }
        _fontBold ??= _fontRegular;
        _fontRegular ??= _fontBold;
    }

    private static void EnsureStyles(float s)
    {
        FindFonts();
        if (_title != null && Mathf.Approximately(s, _stylesScale)) return;
        _stylesScale = s;
        GUIStyle Make(int size, FontStyle fs, TextAnchor anchor, Font font)
        {
            var st = new GUIStyle(GUI.skin.label)
            {
                fontSize = Mathf.Max(8, Mathf.RoundToInt(size * s)),
                fontStyle = font != null ? FontStyle.Normal : fs,
                alignment = anchor,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
            };
            if (font != null) st.font = font;
            st.normal.textColor = Color.white;
            return st;
        }
        _title = Make(19, FontStyle.Bold, TextAnchor.MiddleLeft, _fontBold);
        _type = Make(11, FontStyle.Normal, TextAnchor.MiddleLeft, _fontRegular);
        _status = Make(13, FontStyle.Bold, TextAnchor.MiddleCenter, _fontBold);
        _small = Make(11, FontStyle.Normal, TextAnchor.MiddleRight, _fontRegular);
        _hint = Make(12, FontStyle.Normal, TextAnchor.MiddleCenter, _fontRegular);
        _hint.wordWrap = true;
        _hub = Make(15, FontStyle.Bold, TextAnchor.MiddleCenter, _fontBold);
    }

    // ---------------- helpers ----------------

    private static void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        _roundStyle.Draw(r, false, false, false, false);
        GUI.color = old;
    }

    private static void Edge(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        _roundEdgeStyle.Draw(r, false, false, false, false);
        GUI.color = old;
    }

    private static void Tex(Rect r, Texture t, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, t, ScaleMode.StretchToFill, true);
        GUI.color = old;
    }

    private static void Text(Rect r, string text, GUIStyle st, Color c, float alpha, bool shadow = true)
    {
        Color old = GUI.color;
        if (shadow)
        {
            GUI.color = new Color(0, 0, 0, 0.7f * alpha);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, st);
        }
        GUI.color = new Color(c.r, c.g, c.b, c.a * alpha);
        GUI.Label(r, text, st);
        GUI.color = old;
    }

    private static void Line(Vector2 a, Vector2 b, float width, Color c)
    {
        Vector2 d = b - a;
        float len = d.magnitude;
        if (len < 1f) return;
        float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
        Matrix4x4 m = GUI.matrix;
        GUIUtility.RotateAroundPivot(ang, a);
        Tex(new Rect(a.x, a.y - width / 2f, len, width), _px, c);
        GUI.matrix = m;
    }

    private static Rect Scaled(Rect r, float k)
    {
        Vector2 c = r.center;
        return new Rect(c.x - r.width * k / 2f, c.y - r.height * k / 2f, r.width * k, r.height * k);
    }

    private static void DrawSprite(Rect area, Sprite sp, float alpha)
    {
        Texture2D tex = sp.texture;
        if (tex == null) return;
        Rect tr = sp.textureRect;
        float aspect = tr.width / Mathf.Max(1f, tr.height);
        float w = area.width, h = w / aspect;
        if (h > area.height) { h = area.height; w = h * aspect; }
        var dst = new Rect(area.center.x - w / 2f, area.center.y - h / 2f, w, h);
        var uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
        Color old = GUI.color;
        GUI.color = new Color(1, 1, 1, alpha);
        GUI.DrawTextureWithTexCoords(dst, tex, uv, true);
        GUI.color = old;
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    // ---------------- main draw ----------------

    internal static void Draw()
    {
        IReadOnlyList<DeviceEntry> devices = Selector.Devices;
        int n = devices.Count;
        if (n == 0) return;

        EnsureTextures();
        float s = Selector.UiScale;
        EnsureStyles(s);

        float t = Smooth(Mathf.Clamp01((Time.unscaledTime - _openTime) / 0.14f));
        float alpha = t;
        float pop = Mathf.Lerp(0.9f, 1f, t);
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

        Vector2 c = new Vector2(Screen.width / 2f, Screen.height / 2f);
        float cardW = 230f * s, cardH = 168f * s, gap = 26f * s;

        float layoutR = 255f * s;
        if (n >= 2) layoutR = Mathf.Max(layoutR, (cardW + gap) / (2f * Mathf.Sin(Mathf.PI / n)));
        if (n >= 3) layoutR = Mathf.Max(layoutR, cardH + gap);
        layoutR = Mathf.Min(layoutR, Screen.height / 2f - cardH / 2f - 16f * s);
        layoutR *= pop;

        // backdrop
        float bd = (layoutR + cardW) * 2.3f;
        Tex(new Rect(c.x - bd / 2f, c.y - bd / 2f, bd, bd), _glow, new Color(0, 0, 0, 0.62f * alpha));

        int hovered = Selector.Hovered;

        // hub
        float hubR = Selector.RingRadius * Plugin.Deadzone.Value;
        float hubD = Mathf.Max(hubR * 2f, 120f * s);
        Rect hub = new Rect(c.x - hubD / 2f, c.y - hubD / 2f, hubD, hubD);
        Tex(hub, _disc, new Color(0.05f, 0.055f, 0.055f, 0.85f * alpha));
        Tex(hub, _ring, hovered < 0 ? new Color(Accent.r, Accent.g, Accent.b, 0.9f * alpha) : new Color(1, 1, 1, 0.18f * alpha));

        // link line from hub edge to the hovered card
        if (hovered >= 0)
        {
            float a = Selector.CardAngle(hovered, n) * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(a), -Mathf.Sin(a));
            Vector2 from = c + dir * (hubD / 2f);
            Vector2 to = c + dir * (layoutR - Mathf.Min(cardW, cardH) * 0.45f);
            Line(from, to, 2f * s, new Color(Accent.r, Accent.g, Accent.b, 0.55f * alpha));
        }

        if (hovered >= 0)
        {
            DeviceEntry hd = devices[hovered];
            string action = hd.IsActive ? "TURN OFF" : "TURN ON";
            Text(new Rect(hub.x, hub.y + hubD * 0.22f, hubD, hubD * 0.3f), action, _hub,
                hd.IsActive ? OffColor : OnColor, alpha);
            string sub = hd.ModesCount > 1 ? "RMB: mode" : "release";
            Text(new Rect(hub.x + 6 * s, hub.y + hubD * 0.5f, hubD - 12 * s, hubD * 0.25f), sub, _hint, TextDim, alpha);
        }
        else
        {
            Text(new Rect(hub.x, hub.y + hubD * 0.22f, hubD, hubD * 0.3f), Selector.WeaponLabel, _hub, TextMain, alpha);
            Text(new Rect(hub.x + 6 * s, hub.y + hubD * 0.5f, hubD - 12 * s, hubD * 0.25f), "release = cancel", _hint, TextDim, alpha);
        }

        // cards
        for (int i = 0; i < n; i++)
        {
            DeviceEntry d = devices[i];
            bool hover = i == hovered;
            if (i < _hoverAnim.Length)
                _hoverAnim[i] = Mathf.MoveTowards(_hoverAnim[i], hover ? 1f : 0f, dt * 9f);
            float h = i < _hoverAnim.Length ? Smooth(_hoverAnim[i]) : (hover ? 1f : 0f);

            float ang = Selector.CardAngle(i, n) * Mathf.Deg2Rad;
            Vector2 pos = n == 1
                ? c + new Vector2(0, -layoutR)
                : c + new Vector2(Mathf.Cos(ang) * layoutR, -Mathf.Sin(ang) * layoutR);
            Rect card = Scaled(new Rect(pos.x - cardW / 2f, pos.y - cardH / 2f, cardW, cardH), pop * (1f + 0.06f * h));
            DrawCard(card, d, h, alpha, s);
        }

        // cursor
        Vector2 cur = Selector.Cursor;
        float ds = 10f * s;
        Vector2 cp = new Vector2(c.x + cur.x, c.y - cur.y);
        Tex(new Rect(cp.x - ds, cp.y - ds, ds * 2f, ds * 2f), _glow, new Color(Accent.r, Accent.g, Accent.b, 0.6f * alpha));
        Tex(new Rect(cp.x - ds / 2.5f, cp.y - ds / 2.5f, ds / 1.25f, ds / 1.25f), _disc, new Color(1, 1, 1, 0.95f * alpha));
    }

    private static void DrawCard(Rect r, DeviceEntry d, float h, float alpha, float s)
    {
        float pad = 12f * s;
        Color statusCol = d.IsActive ? OnColor : OffColor;

        // glow behind active / hovered cards
        if (d.IsActive || h > 0.01f)
        {
            Color gc = h > 0.01f ? Accent : OnColor;
            float ga = (d.IsActive ? 0.22f : 0f) + 0.30f * h;
            Rect g = Scaled(r, 1.35f);
            Tex(g, _glow, new Color(gc.r, gc.g, gc.b, ga * alpha));
        }

        Fill(r, new Color(CardFill.r, CardFill.g, CardFill.b, CardFill.a * alpha));

        // header band
        float headerH = 48f * s;
        Rect header = new Rect(r.x, r.y, r.width, headerH);
        Fill(header, new Color(CardHeader.r, CardHeader.g, CardHeader.b, CardHeader.a * alpha));
        Tex(new Rect(r.x + 1, r.y + headerH - 1, r.width - 2, 1), _px, new Color(1, 1, 1, 0.06f * alpha));

        // status stripe on the left edge
        Tex(new Rect(r.x + 4f * s, r.y + 10f * s, 3f * s, headerH - 20f * s), _px,
            new Color(statusCol.r, statusCol.g, statusCol.b, alpha));

        Text(new Rect(r.x + pad + 2 * s, r.y + 6f * s, r.width - pad * 2, 14f * s), d.TypeLabel, _type,
            h > 0.5f ? Accent : TextDim, alpha, shadow: false);
        Text(new Rect(r.x + pad + 2 * s, r.y + 19f * s, r.width - pad * 2, 24f * s), d.Name, _title, TextMain, alpha);

        // icon well
        float footerH = 32f * s;
        Rect well = new Rect(r.x + pad, r.y + headerH + 8f * s, r.width - pad * 2, r.height - headerH - footerH - 14f * s);
        Fill(well, new Color(IconWell.r, IconWell.g, IconWell.b, IconWell.a * alpha));
        Sprite sp = GetIcon(d);
        if (sp != null)
        {
            Rect inner = new Rect(well.x + 6 * s, well.y + 4 * s, well.width - 12 * s, well.height - 8 * s);
            DrawSprite(inner, sp, (d.IsActive || h > 0.5f ? 1f : 0.8f) * alpha);
        }
        else
        {
            Text(well, "...", _status, TextDim, alpha, shadow: false);
        }

        // footer: status pill + mode pips
        float fy = r.yMax - footerH - 2f * s;
        float pillW = 58f * s, pillH = 22f * s;
        Rect pill = new Rect(r.x + pad, fy + (footerH - pillH) / 2f, pillW, pillH);
        Fill(pill, new Color(statusCol.r, statusCol.g, statusCol.b, (d.IsActive ? 0.9f : 0.25f) * alpha));
        Text(pill, d.IsActive ? "ON" : "OFF", _status, d.IsActive ? new Color(0.05f, 0.08f, 0.04f) : TextMain, alpha,
            shadow: false);

        if (d.ModesCount > 1)
        {
            float pip = 8f * s, pipGap = 5f * s;
            int m = Mathf.Min(d.ModesCount, 8);
            float total = m * pip + (m - 1) * pipGap;
            float px = r.xMax - pad - total;
            float py = fy + footerH / 2f - pip / 2f;
            for (int k = 0; k < m; k++)
            {
                bool cur = k == d.Mode;
                Tex(new Rect(px + k * (pip + pipGap), py, pip, pip), _disc,
                    cur ? new Color(Accent.r, Accent.g, Accent.b, alpha) : new Color(1, 1, 1, 0.22f * alpha));
            }
            Text(new Rect(px - 60f * s, fy, 54f * s, footerH), "MODE", _small, TextDim, alpha, shadow: false);
        }

        // border
        Color edge = Color.Lerp(CardEdge, Accent, h);
        Edge(r, new Color(edge.r, edge.g, edge.b, Mathf.Lerp(CardEdge.a, 1f, h) * alpha));
    }
}
