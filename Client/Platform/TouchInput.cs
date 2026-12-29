using System;
using System.Collections.Generic;
using System.Drawing;

namespace Client.Platform
{
    public enum TouchAction { Move, Down, Click, Up }

    /// <summary>
    /// Phase 10: one finger as the game's mouse. A tap is a left click (two quick ones a double click). On the map a held or
    /// dragged finger is the right button: the character runs towards it. On a window a dragged finger drags with the left
    /// button, and a finger held still is a right click.
    /// </summary>
    public sealed class TouchInput
    {
        public const int HoldMilliseconds = 250, RightClickMilliseconds = 500, DoubleTapMilliseconds = 350, HintMilliseconds = 2000;

        private readonly Action<TouchAction, MirMouseButtons, Point, int> _send;
        private readonly Func<bool> _onMap;
        private readonly Queue<(TouchAction Action, MirMouseButtons Button, Point At, int Clicks)> _pending = new();
        private long? _finger;
        private Point _start, _now, _lastTap;
        private DateTime _downAt, _lastTapAt, _upAt;
        private MirMouseButtons _held;
        /// <summary>A finger on the map (not on the joystick) keeps the character running.</summary>
        public bool Running => _held == MirMouseButtons.Right;
        private bool _done, _seen;

        /// <summary>How far (window pixels) a finger may slip and still be a tap.</summary>
        public int Slip { get; set; } = 16;

        /// <summary>The phone's buttons on the screen: true when the finger is theirs. Asked for every finger, so one can hold the
        /// map while another presses a button; the mouse never sees such a finger.</summary>
        public Func<long, Point, bool> Button { get; set; }
        /// <summary>A finger that <see cref="Button"/> took moved, or left the screen (null: all of them, the window lost focus).</summary>
        public Action<long, Point> ButtonMove { get; set; }
        public Action<long?> ButtonUp { get; set; }
        private readonly HashSet<long> _theirs = new();

        /// <summary>What a finger starting to drag up or down from here scrolls: called with how far down it is (window pixels);
        /// null when nothing there scrolls.</summary>
        public Func<Point, Action<int>> Scroll { get; set; }
        private Action<int> _scroll;

        /// <summary>Where a finger that came down here presses (window pixels): the nearest button's place when it just missed one.</summary>
        public Func<Point, Point> Aim { get; set; }
        private Size _aimed;

        /// <param name="onMap">Whether the mouse is over the map (not a window), asked after the move was sent.</param>
        public TouchInput(Action<TouchAction, MirMouseButtons, Point, int> send, Func<bool> onMap) { _send = send; _onMap = onMap; }

        public void Down(long finger, Point at, DateTime time)
        {
            if (Button?.Invoke(finger, at) == true) { _theirs.Add(finger); return; }
            if (_finger != null) return; // one finger is the mouse; others do nothing
            _finger = finger;
            Point aim = Aim?.Invoke(at) ?? at;
            _aimed = new Size(aim.X - at.X, aim.Y - at.Y);
            at = aim;
            _start = _now = at; _downAt = time;
            _held = MirMouseButtons.None; _done = false; _seen = false; _scroll = null;
            Flush();
            _send(TouchAction.Move, MirMouseButtons.None, at, 0);
        }

        public void Move(long finger, Point at, DateTime time)
        {
            if (_theirs.Contains(finger)) { ButtonMove?.Invoke(finger, at); return; }
            if (_finger != finger || _done) return;
            at += _aimed;
            _now = at;
            if (_scroll != null) { _scroll(at.Y - _start.Y); return; }
            if (_held == MirMouseButtons.None)
            {
                if (Math.Abs(at.X - _start.X) <= Slip && Math.Abs(at.Y - _start.Y) <= Slip) return;
                at -= _aimed;
                NoTap();
                bool map = _onMap();
                if (!map && Math.Abs(at.Y - _start.Y) > Math.Abs(at.X - _start.X) && Scroll?.Invoke(_start) is { } scroll)
                {
                    _scroll = scroll;
                    _scroll(at.Y - _start.Y);
                    return;
                }
                Hold(map ? MirMouseButtons.Right : MirMouseButtons.Left);
            }
            _send(TouchAction.Move, _held, at, 0);
        }

        public void Up(long finger, Point at, DateTime time)
        {
            if (_theirs.Remove(finger)) { ButtonUp?.Invoke(finger); return; }
            if (_finger != finger) return;
            _finger = null;
            _upAt = time;
            at += _aimed;
            if (_done) return;
            if (_scroll != null) { _scroll = null; return; }
            if (_held != MirMouseButtons.None)
            {
                // A drag's end is also a click on what is under it, as with a mouse; running (right button) is not.
                if (_held == MirMouseButtons.Left) _send(TouchAction.Click, _held, at, 1);
                _send(TouchAction.Up, _held, at, 1);
                _held = MirMouseButtons.None;
                return;
            }
            bool second = (time - _lastTapAt).TotalMilliseconds <= DoubleTapMilliseconds
                && Math.Abs(at.X - _lastTap.X) <= Slip * 2 && Math.Abs(at.Y - _lastTap.Y) <= Slip * 2;
            _lastTapAt = second ? DateTime.MinValue : time;
            _lastTap = at;
            Press(MirMouseButtons.Left, second ? 2 : 1);
        }

        /// <summary>Once a frame: held fingers, and the presses waiting for the game to see what is under the finger.</summary>
        public void Tick(DateTime time)
        {
            if (_pending.Count > 0 && _seen)
            {
                var next = _pending.Dequeue();
                _send(next.Action, next.Button, next.At, next.Clicks);
                // The click and the button-up come together, a frame after the button went down.
                if (next.Action == TouchAction.Click) Flush();
            }
            _seen = true;

            if (_finger == null || _done || _scroll != null || _held != MirMouseButtons.None) return;
            double held = (time - _downAt).TotalMilliseconds;
            if (held < HoldMilliseconds) return;
            NoTap();
            if (_onMap()) Hold(MirMouseButtons.Right);
            else if (held >= RightClickMilliseconds)
            {
                Press(MirMouseButtons.Right, 1);
                _done = true;
            }
        }

        /// <summary>Whether to show the hint of what is under the "mouse": it stays where the last finger was, so the hint goes
        /// a moment after the finger left.</summary>
        public bool ShowsHint(DateTime time) => _finger != null || (time - _upAt).TotalMilliseconds < HintMilliseconds;

        /// <summary>The window lost focus: let go of everything.</summary>
        public void Cancel()
        {
            Flush();
            _theirs.Clear();
            _scroll = null;
            ButtonUp?.Invoke(null);
            if (_held != MirMouseButtons.None) _send(TouchAction.Up, _held, _now, 1);
            _held = MirMouseButtons.None;
            _finger = null;
        }

        /// <summary>Only a tap goes to the button beside the finger: a drag or a held finger means the place where it is.</summary>
        private void NoTap()
        {
            if (_aimed.IsEmpty) return;
            _start -= _aimed; _now -= _aimed;
            _aimed = Size.Empty;
            _send(TouchAction.Move, MirMouseButtons.None, _start, 0);
        }

        private void Hold(MirMouseButtons button)
        {
            _held = button;
            _send(TouchAction.Down, button, _start, 1);
        }

        private void Press(MirMouseButtons button, int clicks)
        {
            _pending.Enqueue((TouchAction.Down, button, _start, clicks));
            _pending.Enqueue((TouchAction.Click, button, _start, clicks));
            _pending.Enqueue((TouchAction.Up, button, _start, 1));
        }

        private void Flush()
        {
            while (_pending.Count > 0)
            {
                var next = _pending.Dequeue();
                _send(next.Action, next.Button, next.At, next.Clicks);
            }
        }
    }
}
