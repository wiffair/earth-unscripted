using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthUnscripted
{
    public enum MenuPulse { Move, Confirm, Back, Unavailable }

    /// <summary>
    /// Main-thread controller focus for the existing IMGUI menus. Repaint publishes
    /// the actual enabled controls, including scroll content; Update consumes one
    /// input edge. Commands are consumed once by the same control on the next draw.
    /// Screen rectangles are used only for spatial navigation, never game positions.
    /// </summary>
    public sealed class ControllerMenuNavigation
    {
        public enum ControlKind { Button, Choice, Slider, Text, Scroll, Map }
        public sealed class Control
        {
            public int Id, ScrollId = -1;
            public Rect Screen;
            // Reference-canvas rectangle in the immediate scroll content's
            // coordinates. Unlike Screen it does not move when that view scrolls.
            public Rect Local;
            public string Label;
            public ControlKind Kind;
        }

        const float RepeatDelaySeconds = .34f, RepeatIntervalSeconds = .12f;
        readonly List<Control> controls = new List<Control>();
        readonly List<Control> collecting = new List<Control>();
        readonly Stack<int> scrolls = new Stack<int>();
        readonly Dictionary<string,int> identities = new Dictionary<string,int>();
        readonly Dictionary<string, int> rememberedFocus = new Dictionary<string, int>();
        readonly Dictionary<int, int> scrolledFrames = new Dictionary<int, int>();
        string context = "", textTarget = "", completedTarget = "", completedText = "";
        string typed = "", textTitle = "";
        int revealedFocus = int.MinValue, revealedScroll = -1;
        int sequence, focused, activate = -1, adjust, editLimit, heldDirection;
        float repeatAt;
        bool editing, upper;
        bool nativeTextFocused, collectingTextFocus;
        Vector2 scrollMotion, mapMotion;
        float zoomMotion;
        Vector2 windowScreenOrigin;
        string pendingFocusIdentity;
        Action<MenuPulse> pulse;

        public PlayerProfile Profile { get; set; }
        public bool Editing => editing;
        public bool ControllerActive { get; private set; }
        public IReadOnlyList<Control> Controls => controls;
        public Control Focused => controls.Find(control => control.Id == focused);
        public string Context => context;
        public void SetFeedback(Action<MenuPulse> feedback) { pulse = feedback; }
        void Feedback(MenuPulse value) { pulse?.Invoke(value); }

        internal void Begin(string page)
        {
            var matrix = GUI.matrix;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                windowScreenOrigin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            }
            finally { GUI.matrix = matrix; }
            string next = editing ? page + "/keyboard" : page;
            if (next != context)
            {
                rememberedFocus[context] = focused;
                context = next;
                pendingFocusIdentity = null;
                focused = rememberedFocus.TryGetValue(context, out int remembered) ? remembered : 0;
                controls.Clear(); activate = -1; adjust = 0;
                revealedFocus = int.MinValue;
                GUIUtility.keyboardControl = 0;
            }
            // Pointer scrolling owns its position until keyboard/controller focus
            // moves again. A remembered selection must not pull the wheel back.
            if (Event.current.type == EventType.MouseDown || Event.current.type == EventType.ScrollWheel)
            {
                ControllerActive = false;
                revealedFocus = int.MinValue;
            }
            sequence = 0; scrolls.Clear();
            if (Event.current.type == EventType.Repaint) { collecting.Clear(); collectingTextFocus = false; }
        }

        internal void End()
        {
            if (Event.current.type != EventType.Repaint) return;
            controls.Clear(); controls.AddRange(collecting);
            if (pendingFocusIdentity != null && identities.TryGetValue(pendingFocusIdentity,out int requested) &&
                controls.Exists(control=>control.Id==requested))
            {
                focused=requested;
                pendingFocusIdentity=null;
            }
            nativeTextFocused = collectingTextFocus;
            activate = -1; adjust = 0;
            if (Focused == null && controls.Count > 0) focused = controls[0].Id;
        }

        /// <summary>
        /// Apply the canvas transform after removing GUI group/scroll offsets.
        /// Native scaled nested-scroll evidence showed direct GUIToScreenPoint
        /// mixed scaled sizes with unscaled clip offsets. All navigation uses the
        /// same corrected coordinates, including viewport auto-scroll comparisons.
        /// GUI scopes begin at the window root before their groups are opened.
        /// </summary>
        Vector2 ScreenPoint(Vector2 point)
        {
            var matrix = GUI.matrix;
            Vector2 unscaled;
            try
            {
                GUI.matrix = Matrix4x4.identity;
                unscaled = GUIUtility.GUIToScreenPoint(point) - windowScreenOrigin;
            }
            finally { GUI.matrix = matrix; }
            return (Vector2)matrix.MultiplyPoint3x4(unscaled) + windowScreenOrigin;
        }

        internal int Register(Rect rect, string label, ControlKind kind, string identity = null)
        {
            int id = sequence++;
            if(identity!=null)
            {
                string key=context+"/"+identity;
                if(!identities.TryGetValue(key,out id)){id=-1000-identities.Count;identities.Add(key,id);}
            }
            if (GUI.enabled && Event.current.type == EventType.Repaint)
            {
                Vector2 position = ScreenPoint(rect.position);
                Vector2 end = ScreenPoint(rect.position + rect.size);
                collecting.Add(new Control { Id = id, Label = label ?? "", Kind = kind,
                    Screen = new Rect(position, end - position), Local = rect, ScrollId = scrolls.Count > 0 ? scrolls.Peek() : -1 });
            }
            if (GUI.enabled && ControllerActive && focused == id && Event.current.type == EventType.Repaint)
            {
                InterfaceTheme.FocusFrame(new Rect(rect.x-2,rect.y-2,rect.width+4,rect.height+4));
            }
            return id;
        }

        /// <summary>Only a real focused text field reserves keyboard editing keys.</summary>
        internal void ObserveTextFocus(bool value)
        { if (Event.current.type == EventType.Repaint) collectingTextFocus |= value; }

        /// <summary>Restore a stable row after a modal closes and its controls repaint.</summary>
        internal void RestoreFocusIdentity(string identity)
        { pendingFocusIdentity=context+"/"+identity; }

        internal bool TakeActivation(int id)
        {
            if (!GUI.enabled || activate != id) return false;
            activate = -1; return true;
        }
        internal int TakeAdjustment(int id)
        {
            if (!GUI.enabled || focused != id) return 0;
            int result = adjust; adjust = 0; return result;
        }
        internal void MouseSelected(int id)
        { focused = id; ControllerActive = false; revealedFocus = int.MinValue; Feedback(MenuPulse.Confirm); }

        /// <summary>Find a directional neighbour among real enabled controls.</summary>
        public static Control Neighbour(IReadOnlyList<Control> items, Control current, Vector2 direction)
        {
            Control best = null; float score = float.PositiveInfinity;
            if (current == null) return items.Count > 0 ? items[0] : null;
            // A same-row left/right action precedes a diagonally closer action
            // on another row (e.g. CHECK beside PREVIEW, above CERTIFICATES).
            if(direction.y==0)
            {
                foreach(var candidate in items)
                {
                    if(candidate.Id==current.Id||candidate.Id==current.ScrollId||candidate.Kind==ControlKind.Scroll)continue;
                    float forward=Vector2.Dot(candidate.Screen.center-current.Screen.center,direction);
                    float rowGap=Mathf.Abs(candidate.Screen.center.y-current.Screen.center.y);
                    if(forward>=1&&rowGap<=Mathf.Max(3,Mathf.Min(current.Screen.height,candidate.Screen.height)*.25f)&&forward<score){best=candidate;score=forward;}
                }
                if(best!=null)return best;
            }
            // Scrolled list rows keep their displayed order even when the
            // next row is temporarily below the viewport and a footer is nearer.
            if(current.ScrollId>=0&&direction.x==0)
            {
                foreach(var candidate in items)
                {
                    if(candidate.Id==current.Id||candidate.ScrollId!=current.ScrollId)continue;
                    float forward=Vector2.Dot(candidate.Screen.center-current.Screen.center,direction);
                    float across=Mathf.Abs(candidate.Screen.center.x-current.Screen.center.x);
                    float candidateScore=forward+across*.8f;
                    if(forward>=1&&candidateScore<score){best=candidate;score=candidateScore;}
                }
                if(best!=null)return best;
            }
            foreach (var candidate in items)
            {
                if (candidate.Id == current.Id || candidate.Id == current.ScrollId) continue;
                if(candidate.Kind==ControlKind.Scroll)
                {
                    bool populated=false;foreach(var child in items)if(child.ScrollId==candidate.Id){populated=true;break;}
                    if(populated)continue;
                }
                var delta = candidate.Screen.center - current.Screen.center;
                float forward = Vector2.Dot(delta, direction);
                if (forward < 1) continue;
                float across = Mathf.Abs(delta.x * direction.y - delta.y * direction.x);
                // Overlapping columns/rows take precedence over diagonally distant controls.
                float overlap = direction.x == 0
                    ? Mathf.Max(0, Mathf.Max(current.Screen.xMin - candidate.Screen.xMax, candidate.Screen.xMin - current.Screen.xMax))
                    : Mathf.Max(0, Mathf.Max(current.Screen.yMin - candidate.Screen.yMax, candidate.Screen.yMin - current.Screen.yMax));
                float candidateScore = forward + across * .8f + overlap * 3;
                if (candidateScore < score) { score = candidateScore; best = candidate; }
            }
            return best;
        }

        public void Suspend()
        { activate = -1; adjust = 0; heldDirection = 0; scrollMotion = mapMotion = Vector2.zero; zoomMotion = 0; }

        /// <summary>
        /// Route Back through the controls actually rendered by the current view.
        /// Escape and controller Back must cancel a confirmation or close a file
        /// chooser before navigating its owning page. Activation is consumed by
        /// that same control on the next GUI pass; fallback is only for a view
        /// without an enabled Back/cancel control. This never resumes driving.
        /// </summary>
        internal void RequestBack(Action rootBack)
        {
            activate = -1; adjust = 0;
            bool confirmation = controls.Exists(control =>
                control.Label.StartsWith("CONFIRM", StringComparison.OrdinalIgnoreCase) ||
                control.Label.StartsWith("TRUST THIS", StringComparison.OrdinalIgnoreCase));
            var cancel = confirmation ? controls.Find(control =>
                control.Label.StartsWith("CANCEL", StringComparison.OrdinalIgnoreCase)) : null;
            var target = cancel ?? controls.Find(control =>
                control.Label.StartsWith("BACK", StringComparison.OrdinalIgnoreCase))
                ?? controls.Find(control => control.Label.StartsWith("CANCEL / RETURN", StringComparison.OrdinalIgnoreCase))
                ?? controls.Find(control => control.Label == "CANCEL TYPING");
            Feedback(MenuPulse.Back);
            if (target != null) activate = target.Id;
            else if (editing) editing = false;
            else rootBack?.Invoke();
        }

        public void Update(bool enabled, Action rootBack)
        {
            if (!enabled) { Suspend(); return; }
            var pad = Gamepad.current; var keyboard = Keyboard.current;
            bool textFocused = nativeTextFocused;
            bool back = ControllerBindings.Pressed(Profile,"menuBack",pad) || (!textFocused && keyboard?.backspaceKey.wasPressedThisFrame == true);
            bool confirm = ControllerBindings.Pressed(Profile,"menuConfirm",pad) || (!textFocused && keyboard?.enterKey.wasPressedThisFrame == true);
            var selected = Focused;
            float seconds = Mathf.Min(Time.unscaledDeltaTime, .05f);
            Vector2 rightStick = new Vector2(ControllerBindings.Value(Profile,"scrollX",pad),ControllerBindings.Value(Profile,"scrollY",pad));
            scrollMotion = rightStick.sqrMagnitude > .05f ? new Vector2(rightStick.x, -rightStick.y) * (650 * seconds) : Vector2.zero;
            mapMotion = Vector2.zero; zoomMotion = 0;
            if (selected?.Kind == ControlKind.Map)
            {
                var stick = new Vector2(ControllerBindings.Value(Profile,"menuX",pad),ControllerBindings.Value(Profile,"menuY",pad));
                mapMotion = (stick.sqrMagnitude > .08f ? stick : Vector2.zero) + (rightStick.sqrMagnitude > .08f ? rightStick : Vector2.zero);
                mapMotion *= seconds;
                zoomMotion = (ControllerBindings.Value(Profile,"zoomOut",pad)-ControllerBindings.Value(Profile,"zoomIn",pad)) * seconds;
            }
            Vector2 axis = new Vector2((ControllerBindings.Held(Profile,"menuRight",pad)?1:0)-(ControllerBindings.Held(Profile,"menuLeft",pad)?1:0),(ControllerBindings.Held(Profile,"menuUp",pad)?1:0)-(ControllerBindings.Held(Profile,"menuDown",pad)?1:0));
            if (axis.sqrMagnitude < .2f && selected?.Kind != ControlKind.Map) axis = new Vector2(ControllerBindings.Value(Profile,"menuX",pad),ControllerBindings.Value(Profile,"menuY",pad));
            if (!textFocused && keyboard != null)
            {
                axis.x += (keyboard.rightArrowKey.isPressed ? 1 : 0) - (keyboard.leftArrowKey.isPressed ? 1 : 0);
                axis.y += (keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.downArrowKey.isPressed ? 1 : 0);
            }
            int direction = Mathf.Max(Mathf.Abs(axis.x), Mathf.Abs(axis.y)) < .55f ? 0
                : Mathf.Abs(axis.x) > Mathf.Abs(axis.y) ? (axis.x > 0 ? 2 : 1) : (axis.y > 0 ? 3 : 4);
            // A release/repress can be processed between menu updates. Honour
            // the device's new press edge even if no neutral axis was observed;
            // otherwise a quick second tap is swallowed by the hold-repeat delay.
            bool freshDirection = direction switch
            {
                1 => ControllerBindings.Pressed(Profile,"menuLeft",pad) || !textFocused && keyboard?.leftArrowKey.wasPressedThisFrame == true,
                2 => ControllerBindings.Pressed(Profile,"menuRight",pad) || !textFocused && keyboard?.rightArrowKey.wasPressedThisFrame == true,
                3 => ControllerBindings.Pressed(Profile,"menuUp",pad) || !textFocused && keyboard?.upArrowKey.wasPressedThisFrame == true,
                4 => ControllerBindings.Pressed(Profile,"menuDown",pad) || !textFocused && keyboard?.downArrowKey.wasPressedThisFrame == true,
                _ => false
            };
            bool move = direction != 0 && (freshDirection || direction != heldDirection || Time.unscaledTime >= repeatAt);
            if (freshDirection || direction != heldDirection) repeatAt = Time.unscaledTime + RepeatDelaySeconds;
            else if (move) repeatAt = Time.unscaledTime + RepeatIntervalSeconds;
            heldDirection = direction;
            if (back)
            {
                ControllerActive = true;
                RequestBack(rootBack);
                return;
            }
            if (confirm)
            {
                ControllerActive = true;
                if (selected == null) Feedback(MenuPulse.Unavailable);
                else { activate = selected.Id; Feedback(MenuPulse.Confirm); }
                return;
            }
            if (!move) return;
            ControllerActive = true;
            if ((direction == 1 || direction == 2) && (selected?.Kind == ControlKind.Choice || selected?.Kind == ControlKind.Slider))
            { adjust = direction == 2 ? 1 : -1; Feedback(MenuPulse.Move); return; }
            var vector = direction == 1 ? Vector2.left : direction == 2 ? Vector2.right : direction == 3 ? Vector2.down : Vector2.up;
            var next = Neighbour(controls, selected, vector);
            if (next == null) Feedback(MenuPulse.Unavailable);
            else { focused = next.Id; revealedFocus = int.MinValue; GUIUtility.keyboardControl = 0; Feedback(MenuPulse.Move); }
        }

        /// <summary>
        /// Reveal a newly navigated child once, using its content rectangle and
        /// the resolved viewport, then leave scrolling under the user's control.
        /// GUILayout returns a dummy 1x1 rectangle during Layout: issue 110's
        /// circuit selector oscillated when that placeholder drove correction.
        /// Repaint has resolved geometry; local child coordinates also avoid
        /// feeding the previous frame's scaled screen offset back into scrolling.
        /// Each view consumes stick motion at most once per rendered frame.
        /// </summary>
        internal Vector2 BeginScroll(Rect rect, Vector2 position, Rect content)
        {
            int id = Register(rect, "Scroll list", ControlKind.Scroll);
            if (Event.current.type == EventType.Repaint &&
                (!scrolledFrames.TryGetValue(id, out int frame) || frame != Time.frameCount))
            {
                scrolledFrames[id] = Time.frameCount;
                var selected = Focused;
                bool ownsSelection = selected != null && (selected.Id == id || selected.ScrollId == id);
                if (ownsSelection && scrollMotion != Vector2.zero)
                {
                    // Explicit free scrolling wins over selection visibility,
                    // including after stick release. The next focus move reveals.
                    position += scrollMotion;
                    revealedFocus = selected.Id;
                    revealedScroll = id;
                }
                else if (ControllerActive && selected != null && selected.ScrollId == id &&
                    (revealedFocus != selected.Id || revealedScroll != id))
                {
                    Rect child = selected.Local;
                    if (child.yMin < position.y) position.y = child.yMin;
                    else if (child.yMax > position.y + rect.height) position.y = child.yMax - rect.height;
                    if (child.xMin < position.x) position.x = child.xMin;
                    else if (child.xMax > position.x + rect.width) position.x = child.xMax - rect.width;
                    revealedFocus = selected.Id;
                    revealedScroll = id;
                }
                position.x = Mathf.Clamp(position.x, 0, Mathf.Max(0, content.width - rect.width));
                position.y = Mathf.Clamp(position.y, 0, Mathf.Max(0, content.height - rect.height));
            }
            scrolls.Push(id);
            return position;
        }
        internal void EndScroll() { if (scrolls.Count > 0) scrolls.Pop(); }
        internal void MapMotion(int id, out Vector2 movement, out float zoom)
        {
            movement = Vector2.zero; zoom = 0;
            if (focused != id || Event.current.type != EventType.Layout) return;
            movement = mapMotion; zoom = zoomMotion; mapMotion = Vector2.zero; zoomMotion = 0;
        }
        internal string TextValue(int id, string value, int maximum)
        {
            string key = context + "/" + id;
            if (completedTarget == key) { value = completedText; completedTarget = ""; }
            if (TakeActivation(id))
            { textTarget = key; typed = value; editLimit = maximum; textTitle = "Enter text"; editing = true; upper = false; }
            return value;
        }
        public void DrawKeyboard()
        {
            GUI.Box(new Rect(130, 225, 1180, 620), "CONTROLLER KEYBOARD");
            GUI.Label(new Rect(165, 265, 1100, 30), textTitle + " · A / Cross: key · B / Circle: cancel · select DONE to apply");
            typed = GUI.TextField(new Rect(165, 310, 1100, 48), typed, editLimit);
            string[] rows = { "1234567890", "qwertyuiop", "asdfghjkl-", "zxcvbnm_./", ":@\\,!?()[]" };
            for (int row = 0; row < rows.Length; row++) for (int column = 0; column < rows[row].Length; column++)
            {
                string key = rows[row][column].ToString(); if (upper) key = key.ToUpperInvariant();
                if (ControllerMenuGUI.Button(new Rect(165 + column * 110, 380 + row * 57, 100, 48), key) && typed.Length < editLimit) typed += key;
            }
            if (ControllerMenuGUI.Button(new Rect(165, 685, 170, 44), upper ? "LOWER CASE" : "UPPER CASE")) upper = !upper;
            if (ControllerMenuGUI.Button(new Rect(350, 685, 170, 44), "SPACE") && typed.Length < editLimit) typed += " ";
            if (ControllerMenuGUI.Button(new Rect(535, 685, 170, 44), "DELETE")) typed = typed.Length > 0 ? typed.Substring(0, typed.Length - 1) : "";
            if (ControllerMenuGUI.Button(new Rect(720, 685, 170, 44), "CLEAR")) typed = "";
            if (ControllerMenuGUI.Button(new Rect(165, 765, 330, 44), "CANCEL TYPING")) editing = false;
            if (ControllerMenuGUI.Button(new Rect(920, 765, 345, 44), "DONE"))
            { completedTarget = textTarget; completedText = typed; editing = false; }
        }
    }
}
