using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RacingGame
{
    public enum ControlAction
    {
        Accelerate = 0,
        Brake = 1,
        SteerLeft = 2,
        SteerRight = 3,
        Boost = 4,
        Drift = 5,
        Camera = 6,
        Reset = 7
    }

    /// <summary>
    /// Stores, persists, and resolves customizable keyboard bindings for both
    /// Player 1 (Single Player & Multiplayer Monitor 1) and Player 2 (Multiplayer Monitor 2).
    /// </summary>
    public static class ControlBindings
    {
        public const int ActionCount = 8;

        private const string PrefPrefix = "TurboApex_KeyBind_";
        private static bool _loaded;

        private static readonly Key[] _p1Keys = new Key[ActionCount];
        private static readonly Key[] _p2Keys = new Key[ActionCount];

        public static event Action OnBindingsChanged;

        private static readonly Key[] DefaultP1 =
        {
            Key.W,          // Accelerate
            Key.S,          // Brake / Reverse
            Key.A,          // Steer Left
            Key.D,          // Steer Right
            Key.LeftShift,  // Boost (Nitro)
            Key.Space,      // Drift
            Key.C,          // Switch Camera
            Key.R           // Reset Car
        };

        private static readonly Key[] DefaultP2 =
        {
            Key.UpArrow,      // Accelerate
            Key.DownArrow,    // Brake / Reverse
            Key.LeftArrow,    // Steer Left
            Key.RightArrow,   // Steer Right
            Key.Numpad0,      // Boost (Nitro) — also accepts top-row 0 when unbound elsewhere!
            Key.RightCtrl,    // Drift — also accepts RightShift when unbound elsewhere!
            Key.NumpadEnter,  // Switch Camera
            Key.Backspace     // Reset Car
        };

        public static readonly string[] ActionLabels =
        {
            "ACCELERATE",
            "BRAKE / REVERSE",
            "STEER LEFT",
            "STEER RIGHT",
            "NITRO BOOST",
            "DRIFT",
            "SWITCH CAMERA",
            "RESET CAR"
        };

        public static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;

            for (int i = 0; i < ActionCount; i++)
            {
                _p1Keys[i] = LoadKey(1, (ControlAction)i, DefaultP1[i]);
                _p2Keys[i] = LoadKey(2, (ControlAction)i, DefaultP2[i]);
            }
        }

        private static Key LoadKey(int playerIndex, ControlAction action, Key fallback)
        {
            string prefKey = $"{PrefPrefix}P{playerIndex}_{(int)action}";
            int saved = PlayerPrefs.GetInt(prefKey, (int)fallback);
            if (Enum.IsDefined(typeof(Key), saved) && (Key)saved != Key.None)
                return (Key)saved;
            return fallback;
        }

        private static void SaveAll()
        {
            for (int i = 0; i < ActionCount; i++)
            {
                PlayerPrefs.SetInt($"{PrefPrefix}P1_{i}", (int)_p1Keys[i]);
                PlayerPrefs.SetInt($"{PrefPrefix}P2_{i}", (int)_p2Keys[i]);
            }
            PlayerPrefs.Save();
        }

        public static Key GetKey(int playerIndex, ControlAction action)
        {
            EnsureLoaded();
            int idx = Mathf.Clamp((int)action, 0, ActionCount - 1);
            return (playerIndex == 2) ? _p2Keys[idx] : _p1Keys[idx];
        }

        /// <summary>
        /// Rebinds an action for Player 1 or Player 2. If the chosen key is already bound to another
        /// action on either player, cleanly swaps the two bindings to prevent key collisions.
        /// </summary>
        public static void SetKey(int playerIndex, ControlAction action, Key newKey)
        {
            EnsureLoaded();
            if (newKey == Key.None || newKey == Key.Escape) return;

            int targetIdx = Mathf.Clamp((int)action, 0, ActionCount - 1);
            Key[] targetArr = (playerIndex == 2) ? _p2Keys : _p1Keys;
            Key previousKey = targetArr[targetIdx];
            if (previousKey == newKey) return;

            // Swap if already assigned anywhere on P1 or P2
            for (int i = 0; i < ActionCount; i++)
            {
                if (_p1Keys[i] == newKey && !(playerIndex == 1 && i == targetIdx))
                {
                    _p1Keys[i] = previousKey;
                    break;
                }
                if (_p2Keys[i] == newKey && !(playerIndex == 2 && i == targetIdx))
                {
                    _p2Keys[i] = previousKey;
                    break;
                }
            }

            targetArr[targetIdx] = newKey;
            SaveAll();
            OnBindingsChanged?.Invoke();
        }

        public static void ResetPlayerToDefaults(int playerIndex)
        {
            EnsureLoaded();
            if (playerIndex == 2)
            {
                for (int i = 0; i < ActionCount; i++) _p2Keys[i] = DefaultP2[i];
            }
            else
            {
                for (int i = 0; i < ActionCount; i++) _p1Keys[i] = DefaultP1[i];
            }
            SaveAll();
            OnBindingsChanged?.Invoke();
        }

        public static void ResetAllToDefaults()
        {
            EnsureLoaded();
            for (int i = 0; i < ActionCount; i++)
            {
                _p1Keys[i] = DefaultP1[i];
                _p2Keys[i] = DefaultP2[i];
            }
            SaveAll();
            OnBindingsChanged?.Invoke();
        }

        public static bool IsKeyBoundAnywhere(Key key)
        {
            EnsureLoaded();
            for (int i = 0; i < ActionCount; i++)
            {
                if (_p1Keys[i] == key || _p2Keys[i] == key) return true;
            }
            return false;
        }

        public static bool IsKeyPressed(Keyboard kb, int playerIndex, ControlAction action, bool singlePlayerMode)
        {
            if (kb == null) return false;
            Key k = GetKey(playerIndex, action);
            if (CheckKeyPressed(kb, k)) return true;

            // Convenient secondary keys when using default bindings (never interfere with custom keys!)
            if (singlePlayerMode && playerIndex == 1)
            {
                if (action == ControlAction.Accelerate && k == Key.W && CheckKeyPressed(kb, Key.UpArrow)) return true;
                if (action == ControlAction.Brake && k == Key.S && CheckKeyPressed(kb, Key.DownArrow)) return true;
                if (action == ControlAction.SteerLeft && k == Key.A && CheckKeyPressed(kb, Key.LeftArrow)) return true;
                if (action == ControlAction.SteerRight && k == Key.D && CheckKeyPressed(kb, Key.RightArrow)) return true;
                if (action == ControlAction.Boost && k == Key.LeftShift && CheckKeyPressed(kb, Key.RightShift)) return true;
            }
            else if (playerIndex == 2)
            {
                // Allow BOTH Numpad 0 and Top-Row 0 for P2 Boost when on default Numpad0 (great for laptops!)
                if (action == ControlAction.Boost && k == Key.Numpad0 && !IsKeyBoundAnywhere(Key.Digit0) && CheckKeyPressed(kb, Key.Digit0))
                    return true;
                // Allow RightShift as alternate Drift for P2 if still on default RightCtrl and unbound
                if (action == ControlAction.Drift && k == Key.RightCtrl && !IsKeyBoundAnywhere(Key.RightShift) && CheckKeyPressed(kb, Key.RightShift))
                    return true;
            }

            return false;
        }

        public static bool WasKeyPressedThisFrame(Keyboard kb, int playerIndex, ControlAction action, bool singlePlayerMode)
        {
            if (kb == null) return false;
            Key k = GetKey(playerIndex, action);
            if (CheckKeyDownThisFrame(kb, k)) return true;

            if (playerIndex == 2 && action == ControlAction.Camera && k == Key.NumpadEnter &&
                !IsKeyBoundAnywhere(Key.M) && CheckKeyDownThisFrame(kb, Key.M))
                return true;

            return false;
        }

        private static bool CheckKeyPressed(Keyboard kb, Key k)
        {
            if (k == Key.None) return false;
            var ctrl = kb[k];
            return ctrl != null && ctrl.isPressed;
        }

        private static bool CheckKeyDownThisFrame(Keyboard kb, Key k)
        {
            if (k == Key.None) return false;
            var ctrl = kb[k];
            return ctrl != null && ctrl.wasPressedThisFrame;
        }

        public static string FormatKeyName(Key key)
        {
            switch (key)
            {
                case Key.LeftShift: return "L-SHIFT";
                case Key.RightShift: return "R-SHIFT";
                case Key.LeftCtrl: return "L-CTRL";
                case Key.RightCtrl: return "R-CTRL";
                case Key.LeftAlt: return "L-ALT";
                case Key.RightAlt: return "R-ALT";
                case Key.UpArrow: return "UP";
                case Key.DownArrow: return "DOWN";
                case Key.LeftArrow: return "LEFT";
                case Key.RightArrow: return "RIGHT";
                case Key.Space: return "SPACE";
                case Key.Enter: return "ENTER";
                case Key.NumpadEnter: return "NUM ENTER";
                case Key.Backspace: return "BACKSPACE";
                case Key.Tab: return "TAB";
                case Key.Numpad0: return "NUM 0 / 0";
                case Key.Numpad1: return "NUM 1";
                case Key.Numpad2: return "NUM 2";
                case Key.Numpad3: return "NUM 3";
                case Key.Numpad4: return "NUM 4";
                case Key.Numpad5: return "NUM 5";
                case Key.Numpad6: return "NUM 6";
                case Key.Numpad7: return "NUM 7";
                case Key.Numpad8: return "NUM 8";
                case Key.Numpad9: return "NUM 9";
                case Key.Digit0: return "0";
                case Key.Digit1: return "1";
                case Key.Digit2: return "2";
                case Key.Digit3: return "3";
                case Key.Digit4: return "4";
                case Key.Digit5: return "5";
                case Key.Digit6: return "6";
                case Key.Digit7: return "7";
                case Key.Digit8: return "8";
                case Key.Digit9: return "9";
                default: return key.ToString().ToUpperInvariant();
            }
        }

        public static string GetShortSummary(int playerIndex)
        {
            EnsureLoaded();
            string drive = $"{FormatKeyName(GetKey(playerIndex, ControlAction.Accelerate))}/" +
                           $"{FormatKeyName(GetKey(playerIndex, ControlAction.SteerLeft))}/" +
                           $"{FormatKeyName(GetKey(playerIndex, ControlAction.Brake))}/" +
                           $"{FormatKeyName(GetKey(playerIndex, ControlAction.SteerRight))}";
            string boost = FormatKeyName(GetKey(playerIndex, ControlAction.Boost));
            string drift = FormatKeyName(GetKey(playerIndex, ControlAction.Drift));
            string cam = FormatKeyName(GetKey(playerIndex, ControlAction.Camera));
            string fpv = (playerIndex == 2) ? "N" : "B";
            string rst = FormatKeyName(GetKey(playerIndex, ControlAction.Reset));
            return $"Drive: {drive}  |  Boost: {boost}  |  Drift: {drift}  |  1st Person: {fpv}  |  Cam: {cam}  |  Reset: {rst}";
        }
    }
}
