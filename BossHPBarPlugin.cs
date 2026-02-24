using BepInEx;
using BepInEx.Configuration;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BossHPBar
{
    [BepInPlugin("com.yourname.bosshpbar", "Boss HP Bar", "1.0.0")]
    public class BossHPBarPlugin : BaseUnityPlugin
    {
        private void Awake()
        {
            Logger.LogInfo("[BossHPBar] Awake fired!");

            // ── Config ────────────────────────────────────────────────────────
            var cfgHPBarX   = Config.Bind("HPBar",    "BarX",        0.1f,   "Left edge as fraction of screen width");
            var cfgHPBarY   = Config.Bind("HPBar",    "BarY",        0.04f,  "Top edge as fraction of screen height");
            var cfgHPBarW   = Config.Bind("HPBar",    "BarWidth",    0.8f,   "Width as fraction of screen width");
            var cfgHPBarH   = Config.Bind("HPBar",    "BarHeight",   0.035f, "Height as fraction of screen height");
            var cfgHPPct    = Config.Bind("HPBar",    "ShowPercent", true,   "Show numeric HP percentage");
            var cfgHitboxes = Config.Bind("Hitboxes", "Enabled",     true,   "Show hitbox outlines");
            var cfgDPS      = Config.Bind("DPS",      "Enabled",     true,   "Show DPS meter");

            try
            {
                // ── Reflection ────────────────────────────────────────────────
                var asm          = Assembly.Load("Assembly-CSharp");
                var levelType    = asm.GetType("Level");
                var timelineType = asm.GetType("Level+Timeline");

                var currentProp   = levelType.GetProperty("Current",   BindingFlags.Public | BindingFlags.Static);
                var levelTypeProp = levelType.GetProperty("LevelType", BindingFlags.Public | BindingFlags.Instance);
                var timelineProp  = levelType.GetProperty("timeline",  BindingFlags.Public | BindingFlags.Instance);
                var healthField   = timelineType.GetField("health",    BindingFlags.Public | BindingFlags.Instance);
                var damageProp    = timelineType.GetProperty("damage", BindingFlags.Public | BindingFlags.Instance);
                var battleVal     = System.Enum.Parse(asm.GetType("Level+Type"), "Battle");

                Logger.LogInfo("[BossHPBar] Reflection OK");

                var runner = gameObject.AddComponent<ModRunner>();
                runner.Init(
                    cfgHPBarX, cfgHPBarY, cfgHPBarW, cfgHPBarH, cfgHPPct,
                    cfgHitboxes, cfgDPS,
                    currentProp, levelTypeProp, timelineProp,
                    healthField, damageProp, battleVal,
                    asm, Logger);

                Logger.LogInfo("[BossHPBar] Runner attached.");
            }
            catch (System.Exception ex)
            {
                Logger.LogError("[BossHPBar] Awake exception: " + ex);
            }
        }
    }

    public class ModRunner : MonoBehaviour
    {
        // ── Config ────────────────────────────────────────────────────────────
        private ConfigEntry<float> _cfgX, _cfgY, _cfgW, _cfgH;
        private ConfigEntry<bool>  _cfgPct, _cfgHitboxes, _cfgDPS;

        // ── Reflection ────────────────────────────────────────────────────────
        private PropertyInfo _currentProp, _levelTypeProp, _timelineProp;
        private FieldInfo    _healthField;
        private PropertyInfo _damageProp;
        private object       _battleVal;
        private System.Type  _dmgReceiverType;
        private FieldInfo    _drTypeField;        // DamageReceiver.type

        private BepInEx.Logging.ManualLogSource _log;

        // ── HP bar state ──────────────────────────────────────────────────────
        private float _hpPct      = 1f;
        private float _displayHP  = 1f;
        private bool  _inBattle   = false;

        // ── DPS state ─────────────────────────────────────────────────────────
        private float _lastDamage     = 0f;
        private float _dps            = 0f;
        private float _dpsTimer       = 0f;
        private const float DPS_INTERVAL = 1f;

        // ── GUI ───────────────────────────────────────────────────────────────
        private Texture2D _bgTex, _fillTex, _hitboxTex;
        private GUIStyle  _labelStyle;

        // Hitbox colors
        private static readonly Color COL_ENEMY      = new Color(1f,   0.2f, 0.2f, 0.45f); // red
        private static readonly Color COL_PLAYER     = new Color(0.2f, 0.8f, 1f,   0.45f); // cyan
        private static readonly Color COL_PROJECTILE = new Color(1f,   0.9f, 0.1f, 0.35f); // yellow
        private static readonly Color COL_OTHER      = new Color(0.6f, 0.6f, 0.6f, 0.25f); // grey

        private static readonly Color BORDER_ENEMY      = new Color(1f,   0.2f, 0.2f, 1f);
        private static readonly Color BORDER_PLAYER     = new Color(0.2f, 0.8f, 1f,   1f);
        private static readonly Color BORDER_PROJECTILE = new Color(1f,   0.9f, 0.1f, 1f);
        private static readonly Color BORDER_OTHER      = new Color(0.7f, 0.7f, 0.7f, 0.7f);

        public void Init(
            ConfigEntry<float> x, ConfigEntry<float> y,
            ConfigEntry<float> w, ConfigEntry<float> h,
            ConfigEntry<bool> pct,
            ConfigEntry<bool> hitboxes, ConfigEntry<bool> dps,
            PropertyInfo currentProp, PropertyInfo levelTypeProp,
            PropertyInfo timelineProp, FieldInfo healthField,
            PropertyInfo damageProp, object battleVal,
            Assembly asm,
            BepInEx.Logging.ManualLogSource log)
        {
            _cfgX = x; _cfgY = y; _cfgW = w; _cfgH = h; _cfgPct = pct;
            _cfgHitboxes = hitboxes; _cfgDPS = dps;
            _currentProp = currentProp; _levelTypeProp = levelTypeProp;
            _timelineProp = timelineProp; _healthField = healthField;
            _damageProp = damageProp; _battleVal = battleVal;
            _log = log;

            // Reflect DamageReceiver.type field for hitbox coloring
            _dmgReceiverType = asm.GetType("DamageReceiver");
            if (_dmgReceiverType != null)
                _drTypeField = _dmgReceiverType.GetField("type", BindingFlags.Public | BindingFlags.Instance);

            _bgTex      = MakeTex(4, 4, new Color(0f, 0f, 0f, 0.55f));
            _fillTex    = MakeTex(4, 4, new Color(0.85f, 0.15f, 0.15f, 0.9f));
            _hitboxTex  = MakeTex(4, 4, Color.white);

            _log.LogInfo("[BossHPBar] ModRunner initialised.");
        }

        private void Update()
        {
            // ── Resolve current level ─────────────────────────────────────────
            var current = _currentProp.GetValue(null, null);
            if (current == null) { _inBattle = false; return; }

            var levelType = _levelTypeProp.GetValue(current, null);
            if (!levelType.Equals(_battleVal)) { _inBattle = false; return; }

            var timeline = _timelineProp.GetValue(current, null);
            if (timeline == null) { _inBattle = false; return; }

            float maxHP = (float)_healthField.GetValue(timeline);
            if (maxHP <= 0f) { _inBattle = false; return; }

            float dealt = (float)_damageProp.GetValue(timeline, null);
            _hpPct     = Mathf.Clamp01(1f - (dealt / maxHP));
            _inBattle  = true;
            _displayHP = Mathf.Lerp(_displayHP, _hpPct, Time.deltaTime * 8f);

            // ── DPS calculation ───────────────────────────────────────────────
            if (_cfgDPS.Value)
            {
                _dpsTimer += Time.deltaTime;
                if (_dpsTimer >= DPS_INTERVAL)
                {
                    _dps      = (dealt - _lastDamage) / _dpsTimer;
                    _lastDamage = dealt;
                    _dpsTimer = 0f;
                }
            }
        }

        private void OnGUI()
        {
            if (!_inBattle) return;

            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    fontSize  = Mathf.RoundToInt(Screen.height * 0.022f)
                };
                _labelStyle.normal.textColor = Color.white;
            }

            float sw = Screen.width;
            float sh = Screen.height;

            // ── HP Bar ────────────────────────────────────────────────────────
            float bx = _cfgX.Value * sw;
            float by = _cfgY.Value * sh;
            float bw = _cfgW.Value * sw;
            float bh = _cfgH.Value * sh;

            GUI.DrawTexture(new Rect(bx, by, bw, bh), _bgTex);
            float fillW = bw * _displayHP;
            if (fillW > 0f)
                GUI.DrawTexture(new Rect(bx, by, fillW, bh), _fillTex);
            DrawBorder(new Rect(bx, by, bw, bh), 2, new Color(0f, 0f, 0f, 0.8f));
            if (_cfgPct.Value)
            {
                string hpLabel = Mathf.CeilToInt(_hpPct * 100f) + "%";
                GUI.Label(new Rect(bx, by, bw, bh), hpLabel, _labelStyle);
            }

            // ── DPS Meter ─────────────────────────────────────────────────────
            if (_cfgDPS.Value)
            {
                float dpsBgW = sw * 0.12f;
                float dpsBgH = bh;
                float dpsX   = bx + bw + sw * 0.01f;
                float dpsY   = by;

                GUI.DrawTexture(new Rect(dpsX, dpsY, dpsBgW, dpsBgH), _bgTex);
                DrawBorder(new Rect(dpsX, dpsY, dpsBgW, dpsBgH), 2, new Color(0f, 0f, 0f, 0.8f));

                var dpsStyle = new GUIStyle(_labelStyle);
                dpsStyle.fontSize = Mathf.RoundToInt(sh * 0.018f);
                string dpsLabel = _dps.ToString("F1") + " DPS";
                GUI.Label(new Rect(dpsX, dpsY, dpsBgW, dpsBgH), dpsLabel, dpsStyle);
            }

            // ── Hitboxes ──────────────────────────────────────────────────────
            if (_cfgHitboxes.Value && Camera.main != null)
            {
                var colliders = FindObjectsOfType<Collider2D>();
                foreach (var col in colliders)
                {
                    if (!col.enabled) continue;

                    Color fill, border;
                    ClassifyCollider(col, out fill, out border);

                    // Convert world bounds to screen rect
                    Rect screenRect = WorldBoundsToScreenRect(col.bounds);
                    if (screenRect.width < 2f || screenRect.height < 2f) continue;

                    // Fill
                    var prev = GUI.color;
                    GUI.color = fill;
                    GUI.DrawTexture(screenRect, _hitboxTex);

                    // Border
                    GUI.color = border;
                    float t = 1.5f;
                    GUI.DrawTexture(new Rect(screenRect.x,                    screenRect.y,                     screenRect.width, t), _hitboxTex);
                    GUI.DrawTexture(new Rect(screenRect.x,                    screenRect.y + screenRect.height - t, screenRect.width, t), _hitboxTex);
                    GUI.DrawTexture(new Rect(screenRect.x,                    screenRect.y,                     t, screenRect.height), _hitboxTex);
                    GUI.DrawTexture(new Rect(screenRect.x + screenRect.width - t, screenRect.y,                t, screenRect.height), _hitboxTex);

                    GUI.color = prev;
                }
            }
        }

        private void ClassifyCollider(Collider2D col, out Color fill, out Color border)
        {
            // Check if it has a DamageReceiver and what type it is
            if (_dmgReceiverType != null && _drTypeField != null)
            {
                var dr = col.GetComponent(_dmgReceiverType);
                if (dr != null)
                {
                    int typeVal = (int)_drTypeField.GetValue(dr);
                    if (typeVal == 0) // Enemy
                    {
                        fill = COL_ENEMY; border = BORDER_ENEMY; return;
                    }
                    if (typeVal == 1) // Player
                    {
                        fill = COL_PLAYER; border = BORDER_PLAYER; return;
                    }
                }
            }

            // Classify by tag
            string tag = col.gameObject.tag;
            if (tag == "Enemy" || tag == "EnemyProjectile")
            {
                fill = COL_ENEMY; border = BORDER_ENEMY;
            }
            else if (tag == "Player")
            {
                fill = COL_PLAYER; border = BORDER_PLAYER;
            }
            else if (tag == "PlayerProjectile")
            {
                fill = COL_PROJECTILE; border = BORDER_PROJECTILE;
            }
            else
            {
                fill = COL_OTHER; border = BORDER_OTHER;
            }
        }

        private static Rect WorldBoundsToScreenRect(Bounds bounds)
        {
            // Convert world-space AABB corners to screen space
            Vector3 min = Camera.main.WorldToScreenPoint(bounds.min);
            Vector3 max = Camera.main.WorldToScreenPoint(bounds.max);

            // Screen Y is flipped in GUI space
            float screenMinX = Mathf.Min(min.x, max.x);
            float screenMaxX = Mathf.Max(min.x, max.x);
            float screenMinY = Screen.height - Mathf.Max(min.y, max.y);
            float screenMaxY = Screen.height - Mathf.Min(min.y, max.y);

            return new Rect(screenMinX, screenMinY,
                            screenMaxX - screenMinX,
                            screenMaxY - screenMinY);
        }

        private static Texture2D MakeTex(int w, int h, Color col)
        {
            var pixels = new Color[w * h];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = col;
            var tex = new Texture2D(w, h);
            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
        }

        private static void DrawBorder(Rect r, float t, Color c)
        {
            var prev = GUI.color;
            GUI.color = c;
            var lt = Texture2D.whiteTexture;
            GUI.DrawTexture(new Rect(r.x,               r.y,                r.width, t),        lt);
            GUI.DrawTexture(new Rect(r.x,               r.y + r.height - t, r.width, t),        lt);
            GUI.DrawTexture(new Rect(r.x,               r.y,                t,        r.height), lt);
            GUI.DrawTexture(new Rect(r.x + r.width - t, r.y,                t,        r.height), lt);
            GUI.color = prev;
        }
    }
}
