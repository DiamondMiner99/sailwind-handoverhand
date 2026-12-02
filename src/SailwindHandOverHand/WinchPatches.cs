using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SailwindHandOverHand
{
    /// <summary>
    /// Three prefixes on GPButtonRopeWinch (Update, OnActivate, OnUnactivate), applied by hand rather than through
    /// PatchAll so that a failure leaves the game exactly as it was. They go in together or not at all. On GoPointer,
    /// three prefixes (LateUpdate, AltButtonDown, AltButtonHeld) guard the carried item and right click, and a LateUpdate
    /// postfix keeps the held winch's look text up. Each of those is optional and fails on its own.
    ///
    /// GoPointer.LateUpdate calls Click, OnActivate() and OnActivate(pointer) on main button down, and OnUnactivate(),
    /// OnUnactivate(pointer) and Unclick on main button up. A winch keeps its stock controls, mouse or keyboard: the rope
    /// is taken hold of where its tail is drawn (Tails), so the OnActivate prefix only takes a click on a winch for a rope
    /// in front of it. With no tails to take hold of and the winch controls on mouse, it takes hold of the clicked winch's
    /// rope instead of locking the view, as before tails. While a rope is held the Update prefix moves it with the hand.
    /// Every other winch and every other pointer type run stock code.
    /// </summary>
    internal static class WinchPatches
    {
        // The activation the OnActivate prefix took over, so only its matching OnUnactivate skips the stock one. A hold
        // can end before the button comes up, so this is not the same as the hold.
        private static GPButtonRopeWinch _swallowed;
        private static GoPointer _swallowedBy;
        // The winch whose rope that click took hold of (the clicked one, or another whose rope lay in front of it), so its
        // release ends that hold and no other.
        private static GPButtonRopeWinch _swallowedTook;

        /// <summary>True once the carried-item guard on GoPointer.LateUpdate is in place.</summary>
        internal static bool DropGuarded { get; private set; }

        /// <summary>
        /// True once a press that took hold of a rope in front of something the pointer is on can be kept from clicking
        /// that too (PointerPressPrefix, Grip.Suppresses).
        /// </summary>
        internal static bool PressGuarded { get; private set; }

        /// <summary>True once right click is kept from the item in hand and what the pointer is on while a rope has it.</summary>
        internal static bool AltGuarded { get; private set; }

        /// <summary>
        /// True once a winch can be shown as looked at while its rope is (Tails.Readout): its look text shown at the winch
        /// (PointerLateUpdatePostfix) and its outline kept off (ButtonLatePrefix).
        /// </summary>
        internal static bool LooksThroughRope { get; private set; }

        /// <summary>
        /// True once the winch's three prefixes are in. Without them a held rope is not driven (UpdatePrefix), so nothing
        /// takes hold, the tails' rope included (Tails.HoldsFromRope).
        /// </summary>
        internal static bool Installed { get; private set; }

        internal static bool Install(Harmony harmony)
        {
            if (!WinchAccess.Bind()) return false;

            MethodInfo update = AccessTools.DeclaredMethod(typeof(GPButtonRopeWinch), "Update", Type.EmptyTypes);
            MethodInfo activate = AccessTools.DeclaredMethod(typeof(GPButtonRopeWinch), "OnActivate", new[] { typeof(GoPointer) });
            MethodInfo unactivate = AccessTools.DeclaredMethod(typeof(GPButtonRopeWinch), "OnUnactivate", new[] { typeof(GoPointer) });
            if (update == null || activate == null || unactivate == null)
            {
                Plugin.Log.LogWarning("Could not find the winch's Update, OnActivate or OnUnactivate.");
                return false;
            }

            try
            {
                // OnActivate last: a hold can only start once the other two are in place to run it and end it.
                harmony.Patch(update, prefix: new HarmonyMethod(typeof(WinchPatches), nameof(UpdatePrefix)));
                harmony.Patch(unactivate, prefix: new HarmonyMethod(typeof(WinchPatches), nameof(OnUnactivatePrefix)));
                harmony.Patch(activate, prefix: new HarmonyMethod(typeof(WinchPatches), nameof(OnActivatePrefix)));
                Installed = true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Could not patch the winch: " + e.Message);
                Installed = false;
                try { harmony.UnpatchSelf(); } catch { }
                return false;
            }

            // Optional. Shift on a winch lets its rope out at WinchQuickRelease of its fastest crank, not the game's double,
            // so the winch is the steady way and right click on the rope the quick one. Without it, the game's own.
            MethodInfo quick = AccessTools.DeclaredMethod(typeof(GPButtonRopeWinch), "AddQuickReleaseInput", Type.EmptyTypes);
            FieldInfo input = AccessTools.Field(typeof(GPButtonRopeWinch), "currentInput");
            if (quick != null && input != null && input.FieldType == typeof(float))
            {
                try { harmony.Patch(quick, prefix: new HarmonyMethod(typeof(WinchPatches), nameof(QuickReleasePrefix))); }
                catch (Exception e) { Plugin.Log.LogWarning("Shift on a winch lets go at the game's own speed: " + e.Message); }
            }
            else Plugin.Log.LogWarning("Could not find the winch's quick release. Shift on a winch lets go at the game's own speed.");

            // Optional. Without it, right click while holding a rope also uses the item in your hand (eating, drinking)
            // or whatever the pointer is on, as well as letting the rope run.
            MethodInfo altDown = AccessTools.DeclaredMethod(typeof(GoPointer), "AltButtonDown", Type.EmptyTypes);
            MethodInfo altHeld = AccessTools.DeclaredMethod(typeof(GoPointer), "AltButtonHeld", Type.EmptyTypes);
            if (altDown != null && altHeld != null && altDown.ReturnType == typeof(bool) && altHeld.ReturnType == typeof(bool))
            {
                try
                {
                    harmony.Patch(altDown, prefix: new HarmonyMethod(typeof(WinchPatches), nameof(AltPrefix)));
                    harmony.Patch(altHeld, prefix: new HarmonyMethod(typeof(WinchPatches), nameof(AltPrefix)));
                    AltGuarded = true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Right click while holding a rope will also use the item in your hand: " + e.Message);
                    AltGuarded = false;
                    try
                    {
                        harmony.Unpatch(altDown, HarmonyPatchType.All, harmony.Id);
                        harmony.Unpatch(altHeld, HarmonyPatchType.All, harmony.Id);
                    }
                    catch { }
                }
            }
            else
            {
                Plugin.Log.LogWarning("Could not find the pointer's right click checks. Right click while holding a rope will also use the item in your hand.");
            }

            // Optional. Without it, a winch clicked while carrying an item gets its stock controls (Grip.CanTakeHold).
            MethodInfo pointerLate = AccessTools.DeclaredMethod(typeof(GoPointer), "LateUpdate", Type.EmptyTypes);
            FieldInfo timer = AccessTools.DeclaredField(typeof(GoPointer), "timerAfterPickup");
            if (pointerLate != null && timer != null && timer.FieldType == typeof(float))
            {
                try
                {
                    harmony.Patch(pointerLate, prefix: new HarmonyMethod(typeof(WinchPatches), nameof(PointerLateUpdatePrefix)));
                    DropGuarded = true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Winches clicked while carrying an item keep their stock controls: " + e.Message);
                    try { harmony.Unpatch(pointerLate, HarmonyPatchType.All, harmony.Id); } catch { }
                }
            }
            else
            {
                Plugin.Log.LogWarning("Could not find the pointer's carried item timer. Winches clicked while carrying an item keep their stock controls.");
            }

            // Optional. Without it, rope lying in front of an item cannot be taken hold of there; the click is the item's.
            FieldInfo pointed = AccessTools.DeclaredField(typeof(GoPointer), "pointedAtButton");
            MethodInfo pressPrefix = AccessTools.DeclaredMethod(typeof(WinchPatches), nameof(PointerPressPrefix));
            if (pointerLate != null && pointed != null && pointed.FieldType == typeof(GoPointerButton) && pressPrefix != null)
            {
                MethodInfo pressPostfix = AccessTools.DeclaredMethod(typeof(WinchPatches), nameof(PointerPressPostfix));
                try
                {
                    harmony.Patch(pointerLate, prefix: new HarmonyMethod(pressPrefix), postfix: new HarmonyMethod(pressPostfix));
                    PressGuarded = true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("Rope lying in front of an item cannot be taken hold of there: " + e.Message);
                    try { harmony.Unpatch(pointerLate, pressPrefix); } catch { }
                    try { harmony.Unpatch(pointerLate, pressPostfix); } catch { }
                }
            }

            // Optional. Without it, the held winch's text (SailInfo's trim and efficiency, for one) shows only while the
            // crosshair is on the winch, as in stock.
            AccessTools.FieldRef<LookUI, TextMesh> hint = TextField("hintText");
            AccessTools.FieldRef<LookUI, TextMesh> controls = TextField("controlsText");
            if (pointerLate != null && hint != null && controls != null)
            {
                try
                {
                    harmony.Patch(pointerLate, postfix: new HarmonyMethod(typeof(WinchPatches), nameof(PointerLateUpdatePostfix)));
                    _hintText = hint;
                    _controlsText = controls;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("The held winch's text shows only while you look at it: " + e.Message);
                    // Only this postfix: the press guard's (PointerPressPostfix) stays.
                    try { harmony.Unpatch(pointerLate, AccessTools.DeclaredMethod(typeof(WinchPatches), nameof(PointerLateUpdatePostfix))); } catch { }
                }
            }
            else
            {
                Plugin.Log.LogWarning("Could not find the look text. The held winch's text shows only while you look at it.");
            }

            // Optional. Without it, a winch's text (SailInfo's trim and efficiency, for one) shows only while the
            // crosshair is on the winch, not while it is on the winch's rope.
            MethodInfo buttonLate = AccessTools.DeclaredMethod(typeof(GoPointerButton), "LateUpdate", Type.EmptyTypes);
            FieldInfo looked = AccessTools.DeclaredField(typeof(GoPointerButton), "isLookedAt");
            MethodInfo latePrefix = AccessTools.DeclaredMethod(typeof(WinchPatches), nameof(ButtonLatePrefix));
            MethodInfo latePostfix = AccessTools.DeclaredMethod(typeof(WinchPatches), nameof(ButtonLatePostfix));
            if (_hintText != null && buttonLate != null && looked != null && looked.FieldType == typeof(bool) && !looked.IsStatic)
            {
                try
                {
                    harmony.Patch(buttonLate, prefix: new HarmonyMethod(latePrefix), postfix: new HarmonyMethod(latePostfix));
                    LooksThroughRope = true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("A winch's text shows only while you look at the winch, not its rope: " + e.Message);
                    try { harmony.Unpatch(buttonLate, latePrefix); } catch { }
                    try { harmony.Unpatch(buttonLate, latePostfix); } catch { }
                }
            }
            return true;
        }

        /// <summary>
        /// A winch looked at through its rope (Tails.HidesOutline) is not outlined: it is not looked at while
        /// GoPointerButton.LateUpdate sets its outline (UpdateColor), and is again after it (ButtonLatePostfix). That also
        /// keeps the stock code from counting it toward no longer being looked at, as Tails looks at it each frame.
        /// </summary>
        private static void ButtonLatePrefix(GoPointerButton __instance, ref bool ___isLookedAt, out bool __state)
        {
            __state = ___isLookedAt && Tails.HidesOutline(__instance);
            if (__state) ___isLookedAt = false;
        }

        private static void ButtonLatePostfix(ref bool ___isLookedAt, bool __state)
        {
            if (__state) ___isLookedAt = true;
        }

        private static AccessTools.FieldRef<LookUI, TextMesh> _hintText;
        private static bool _lookTextFaulted;
        private static AccessTools.FieldRef<LookUI, TextMesh> _controlsText;

        private static AccessTools.FieldRef<LookUI, TextMesh> TextField(string name)
        {
            FieldInfo field = AccessTools.DeclaredField(typeof(LookUI), name);
            if (field == null || field.FieldType != typeof(TextMesh) || field.IsStatic) return null;
            try { return AccessTools.FieldRefAccess<LookUI, TextMesh>(field); }
            catch { return null; }
        }

        private static bool OnActivatePrefix(GPButtonRopeWinch __instance, GoPointer activatingPointer)
        {
            // The winch whose rope is being taken hold of, for blaming a fault on it.
            GPButtonRopeWinch taking = null;
            try
            {
                // A new click from the mouse pointer replaces whatever it clicked before (GoPointer keeps one
                // clickedButton), even when the old one never got its OnUnactivate, as when the button came up in a menu.
                if (activatingPointer != null && activatingPointer.type == GoPointer.PointerType.crosshairMouse)
                {
                    _swallowed = null;
                    _swallowedBy = null;
                    _swallowedTook = null;
                }
                // A rope drawn in front of the winch, nearer along the line of sight (Tails.AimedRope finds nothing behind
                // anything the pointer hits), is taken hold of instead of working the winch.
                // Taking hold of a rope where it lies needs empty hands, as on the deck (Tails.FreePress).
                bool mouse = activatingPointer != null && activatingPointer.type == GoPointer.PointerType.crosshairMouse
                    && activatingPointer.GetHeldItem() == null && !GameState.wasInSettingsMenu;
                float at = float.MaxValue, ropeTo = 0f;
                GPButtonRopeWinch rope = mouse && Tails.HoldsFromRope() && Tails.TakesInFrontOfWinch()
                    ? Tails.AimedRope(activatingPointer, false, out at, out ropeTo) : null;
                // Clearly in front of where the click landed on the winch.
                if (rope != null && at > Tails.HitOn(__instance, activatingPointer) - 0.03f) rope = null;
                if (rope != null && Grip.CanTakeHold(rope, activatingPointer))
                {
                    taking = rope;
                    _swallowedTook = rope;
                    // Another winch's rope: this one is not worked, so it is not left clicked.
                    if (!ReferenceEquals(rope, __instance)) __instance.Unclick();
                    else Grip.WinchClicked(__instance);
                    Grip.BeginFromRope(rope, activatingPointer, ropeTo);
                }
                else
                {
                    // The winch is worked: a cast off rope on it is made fast.
                    Grip.WinchClicked(__instance);
                    // Its stock controls, when its rope has a tail to take hold of. With none (tails off, or none drawn
                    // for this rope) and the controls on mouse, the click takes hold of its rope instead.
                    if (Tails.Drawn(__instance) || !Settings.winchesWithMouse || !Grip.CanTakeHold(__instance, activatingPointer))
                        return true;
                    taking = __instance;
                    _swallowedTook = __instance;
                    Grip.Begin(__instance, activatingPointer, false);
                }
                _swallowed = __instance;
                _swallowedBy = activatingPointer;
                return false;
            }
            catch (Exception e)
            {
                _swallowed = null;
                _swallowedBy = null;
                _swallowedTook = null;
                Faults.Report("taking hold of a rope", e, taking ?? __instance);
                // The stock click that follows handles its own press.
                Grip.ForgetPress();
                if (taking != null && !ReferenceEquals(taking, __instance))
                {
                    // Aimed at another winch's rope, not at this winch: this one is not worked either, and its release is
                    // swallowed with the click.
                    _swallowed = __instance;
                    _swallowedBy = activatingPointer;
                    return false;
                }
                // Report lets go, which unclicks the winch. The stock OnActivate that runs next needs it clicked the
                // way GoPointer left it (Click(movement) just before OnActivate), or its Update never drives the rope.
                try
                {
                    if (activatingPointer != null && !__instance.IsCliked()) __instance.Click(activatingPointer.movement);
                }
                catch { }
                return true;
            }
        }

        private static bool OnUnactivatePrefix(GPButtonRopeWinch __instance, GoPointer activatingPointer)
        {
            if (!ReferenceEquals(__instance, _swallowed) || !ReferenceEquals(activatingPointer, _swallowedBy)) return true;
            GPButtonRopeWinch took = _swallowedTook;
            _swallowed = null;
            _swallowedBy = null;
            _swallowedTook = null;
            try
            {
                // The hold this click took, on this winch's rope or on another's in front of it.
                if (took != null && Grip.Holds(took))
                {
                    Grip.Released();
                    Grip.End(true);
                }
            }
            catch (Exception e)
            {
                Faults.Report("letting go of a rope", e, took ?? __instance);
            }
            // The stock OnActivate did not run for this click, so there is no view lock to undo.
            return false;
        }

        private static bool _audioFaulted, _materialFaulted;

        private static bool UpdatePrefix(GPButtonRopeWinch __instance)
        {
            if (!Grip.Holds(__instance)) return true;
            try
            {
                if (!Grip.StillAllowed())
                {
                    // End zeroes the input and unclicks the winch, so the stock Update that follows takes its idle path.
                    Grip.End(true);
                    return true;
                }
                Grip.Drive(Time.deltaTime);
                // The tail of the stock Update, after the input chain. A fault of the stock code's own (no free audio
                // source, say) is not this winch's hauling failing.
                // Left alone for the rest of the session once it faults.
                if (!_audioFaulted)
                {
                    try
                    {
                        WinchAccess.UpdateAudio(__instance);
                    }
                    catch (Exception e)
                    {
                        _audioFaulted = true;
                        Faults.LogOnce("playing a held winch's sound", e);
                    }
                }
                if (!_materialFaulted)
                {
                    try
                    {
                        if (WinchAccess.RopeEffect(__instance) != null) WinchAccess.UpdateMaterial(__instance);
                    }
                    catch (Exception e)
                    {
                        _materialFaulted = true;
                        Faults.LogOnce("running a held winch's rope texture", e);
                    }
                }
                return false;
            }
            catch (Exception e)
            {
                Faults.Report("hauling", e, __instance);
                return true;
            }
        }

        private static bool _quickFaulted;

        /// <summary>
        /// The stock quick release (Shift held on a winch, letting out) sets the winch's input to -100, twice the fastest
        /// crank (LimitInput's 50); this sets it to WinchQuickRelease of that crank instead. At 2 the game's own runs.
        /// </summary>
        private static bool QuickReleasePrefix(ref float ___currentInput)
        {
            if (_quickFaulted || Faults.StoodDown) return true;
            try
            {
                float share = Plugin.WinchQuickRelease.Value;
                if (share >= 1.999f) return true;
                // Never slower than the winch is already being cranked out.
                if (___currentInput <= 0f && GameInput.GetKey(InputName.Run))
                    ___currentInput = Mathf.Min(___currentInput, -50f * Mathf.Clamp(share, 0.25f, 2f));
                return false;
            }
            catch (Exception e)
            {
                _quickFaulted = true;
                Faults.LogOnce("slowing the winch's quick release", e);
                return true;
            }
        }

        /// <summary>
        /// While the mouse pointer holds a rope its right click lets that rope run and does nothing else. Grip.Drive reads
        /// the key through GameInput, which this does not touch.
        /// </summary>
        private static bool AltPrefix(GoPointer __instance, ref bool __result)
        {
            if (!Grip.OwnsRightClick(__instance) && !Tails.OwnsRightClick(__instance)) return true;
            __result = false;
            return false;
        }

        /// <summary>
        /// With nothing under the crosshair, GoPointer.LateUpdate drops a carried item when the main button comes up, and
        /// with autoThrow on it charges a throw while the button is held. The stock mouse winch locked the view so the
        /// crosshair stayed on the winch; a hold does not, so the press that took hold would drop or throw what the
        /// player carries. That branch only opens once timerAfterPickup reaches 0.66, and LateUpdate adds deltaTime * 4
        /// before checking, so this keeps it at 0.65 for that press. The small held item's follow lerp, which uses the
        /// same timer, runs at 0.65 instead of 1 meanwhile.
        /// </summary>
        private static void PointerLateUpdatePrefix(GoPointer __instance, ref float ___timerAfterPickup)
        {
            try
            {
                if (!Grip.OwnsPress(__instance)) return;
                float cap = 0.65f - Time.deltaTime * 4f;
                if (___timerAfterPickup > cap) ___timerAfterPickup = cap;
            }
            catch (Exception e)
            {
                Faults.LogOnce("guarding a carried item", e);
            }
        }

        /// <summary>
        /// On the frame a press took hold of a rope lying in front of something the pointer is on (Grip.Suppresses), the
        /// pointer is on nothing for GoPointer.LateUpdate, so the press does not click that as well.
        /// </summary>
        private static void PointerPressPrefix(GoPointer __instance, ref GoPointerButton ___pointedAtButton)
        {
            try
            {
                if (!Grip.Suppresses(__instance)) return;
                // Kept to be put back after (PointerPressPostfix): the pointer looks again only at its next FixedUpdate.
                _pressHidden = ___pointedAtButton;
                _pressHiddenFrom = __instance;
                _pressHiddenFrame = Time.frameCount;
                ___pointedAtButton = null;
            }
            catch (Exception e)
            {
                Faults.LogOnce("keeping a press from what is behind a rope", e);
            }
        }

        // What PointerPressPrefix hid from the pointer, from which pointer, and on which frame.
        private static GoPointerButton _pressHidden;
        private static GoPointer _pressHiddenFrom;
        private static int _pressHiddenFrame = -1;

        /// <summary>The pointer is on what it was on again, once the press has passed it by.</summary>
        private static void PointerPressPostfix(GoPointer __instance, ref GoPointerButton ___pointedAtButton)
        {
            if (!ReferenceEquals(__instance, _pressHiddenFrom)) return;
            try
            {
                // Only on the frame it was hidden: one kept from a frame whose LateUpdate threw is dropped.
                if (_pressHiddenFrame == Time.frameCount && ___pointedAtButton == null) ___pointedAtButton = _pressHidden;
            }
            catch (Exception e)
            {
                Faults.LogOnce("putting back what is behind a rope", e);
            }
            finally
            {
                _pressHidden = null;
                _pressHiddenFrom = null;
            }
        }

        // LookUI.HideIcons, looked for once (PointerLateUpdatePostfix).
        private static bool _hideIconsLooked;
        private static Action<LookUI> _hideIcons;

        /// <summary>
        /// GoPointer.LateUpdate shows the look text of whatever the crosshair is on, so a held winch's text (its
        /// description, which SailInfo fills while the winch is clicked) goes away when the view leaves it. While a rope is
        /// held this shows the held winch's text instead, where the stock code puts it, at the winch. While the view is on
        /// a rope not held (Tails.Readout), it shows that rope's winch's text, there too. ShowLookText only writes the description once the same button
        /// has been shown for 0.01 s, which never happens when another button wins every other call, so the description
        /// is written here. The stock control hint for a winch (arrows for release and pull, or "use") does not apply to
        /// a rope held or looked at and is left blank.
        /// </summary>
        private static void PointerLateUpdatePostfix(GoPointer __instance, GoPointerButton ___pointedAtButton)
        {
            if (_lookTextFaulted) return;
            try
            {
                GPButtonRopeWinch winch;
                bool rope = false;
                if (Grip.Active)
                {
                    if (!ReferenceEquals(__instance, Grip.Pointer)) return;
                    winch = Grip.Winch;
                }
                else if (LooksThroughRope && Tails.Readout(__instance, out winch)) rope = true;
                else return;
                LookUI look = __instance.lookUI;
                if (winch == null || look == null || GameState.inCursorMenu) return;
                // On the held winch itself, the stock code has just shown its text.
                // With the controls on keyboard, the stock code clears the text of the clicked winch it is on.
                if (rope || !ReferenceEquals(___pointedAtButton, winch) || !Settings.winchesWithMouse)
                {
                    look.ShowLookText(winch);
                    TextMesh hint = _hintText(look);
                    if (hint != null && Settings.hintTextEnabled) hint.text = winch.description;
                }
                TextMesh controls = _controlsText(look);
                if (controls != null) controls.text = "";
                // The stock hint's button icons go with its text (with the controls on keyboard, ShowLookText shows the
                // left button's for "use").
                if (!_hideIconsLooked)
                {
                    _hideIconsLooked = true;
                    // On its own: without it only the icons stay.
                    try
                    {
                        MethodInfo hide = typeof(LookUI).GetMethod("HideIcons", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                            null, Type.EmptyTypes, null);
                        if (hide != null) _hideIcons = (Action<LookUI>)Delegate.CreateDelegate(typeof(Action<LookUI>), hide);
                    }
                    catch (Exception e)
                    {
                        Faults.LogOnce("finding the look text's icons", e);
                    }
                }
                if (_hideIcons != null) _hideIcons(look);
            }
            catch (Exception e)
            {
                // Once is enough: the stock look text is back from the next frame.
                _lookTextFaulted = true;
                Faults.LogOnce("showing the held winch's text", e);
            }
        }
    }
}
