using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Ftue;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.Dread;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using SpireAdvisor.Game;

namespace Sts2Rl.SpireObs;

/// <summary>
/// "Start the next run": in full auto, a solo run that is over is followed by another one with the same character, mode and
/// ascension, started through the game's own buttons. Off by default. The way through the menus follows SpireAdvisor's
/// Game/AutoPlay.cs by YuuLuo (MIT).
/// </summary>
public static class NextRun
{
    /// <summary>Asked again before every click, so that switching it off stops the way through the menus at once.</summary>
    public static Func<bool> Wanted = static () => false;

    public static bool Busy => _nextRunBusy;

    private static bool _nextRunBusy;
    private static RunState? _nextRunAfter; // the finished run that was already dealt with
    private static string? _nextCharacter;
    private static int _nextAscension;
    private static GameMode _nextMode;
    private static bool _nextRotating;

    private static bool NextRunWanted => Wanted();

    /// <summary>True when the run on screen is over and the way to the next one has begun.</summary>
    public static bool TryBegin()
    {
        RunManager rm = RunManager.Instance;
        RunState? run = rm.DebugOnlyGetState();
        if (run == null || !NextRunWanted || ReferenceEquals(run, _nextRunAfter)
            || !(rm.HasRunEnded || (run.IsGameOver && NOverlayStack.Instance?.Peek() is NGameOverScreen)))
        {
            return false;
        }
        _nextRunAfter = run;
        if (run.Players.Count != 1 || run.IsCustomGame || run.GameMode is not (GameMode.Standard or GameMode.Dread))
        {
            return false;
        }
        _nextCharacter = run.Players[0].Character.Id.Entry;
        _nextAscension = run.AscensionLevel;
        _nextMode = run.GameMode;
        _nextRotating = run.Players[0].ExtraFields?.IsPlayingRotatingCharacter ?? false;
        _nextRunBusy = true;
        _ = StartNextRunAsync();
        return true;
    }

    private static void LogNext(string text) => GD.Print($"[Sts2SpireSpirit] Next run: {text}");

    private static async Task<bool> WaitUntil(Func<bool> cond, double timeoutSeconds)
    {
        double deadline = Time.GetTicksMsec() / 1000.0 + timeoutSeconds;
        while (!cond())
        {
            if (Time.GetTicksMsec() / 1000.0 > deadline)
            {
                return false;
            }
            await Assist.Frames(2);
        }
        return true;
    }

    private static async Task WaitMsResponsive(int totalMs)
    {
        ulong end = Time.GetTicksMsec() + (ulong)totalMs;
        while (NextRunWanted && Time.GetTicksMsec() < end)
        {
            await Assist.Frames(3);
        }
    }

    private static async Task StartNextRunAsync()
    {
        try
        {
            NGameOverScreen? go = null;
            await WaitUntil(() => (go = NOverlayStack.Instance?.Peek() as NGameOverScreen) != null || !RunManager.Instance.IsInProgress, 20);
            if (!NextRunWanted)
            {
                return;
            }
            if (go != null && GodotObject.IsInstanceValid(go))
            {
                NGameOverContinueButton? cont = go._continueButton ?? Assist.FindAll<NGameOverContinueButton>(go).FirstOrDefault();
                if (cont != null && await WaitUntil(() => !GodotObject.IsInstanceValid(go) || (GodotObject.IsInstanceValid(cont) && cont.IsEnabled && cont.IsVisibleInTree()), 20))
                {
                    if (!NextRunWanted) return;
                    if (GodotObject.IsInstanceValid(go) && GodotObject.IsInstanceValid(cont) && cont.IsEnabled && cont.IsVisibleInTree())
                    {
                        cont.ForceClick();
                    }
                }

                // Wait for either Daily mode's LeaderboardButton or the MainMenuButton to become ready.
                NGameOverContinueButton? lbBtn = null;
                NReturnToMainMenuButton? mmBtn = null;
                await WaitUntil(() =>
                {
                    if (!GodotObject.IsInstanceValid(go)) return true;
                    lbBtn = go._leaderboardButton;
                    mmBtn = go._mainMenuButton ?? Assist.FindAll<NReturnToMainMenuButton>(go).FirstOrDefault();
                    bool lbReady = lbBtn != null && GodotObject.IsInstanceValid(lbBtn) && lbBtn.Visible && lbBtn.IsEnabled;
                    bool mmReady = mmBtn != null && GodotObject.IsInstanceValid(mmBtn) && mmBtn.Visible && mmBtn.IsEnabled;
                    return lbReady || mmReady;
                }, 35);
                if (!NextRunWanted)
                {
                    return;
                }
                if (GodotObject.IsInstanceValid(go) && lbBtn != null && GodotObject.IsInstanceValid(lbBtn) && lbBtn.Visible && lbBtn.IsEnabled)
                {
                    lbBtn.ForceClick();
                    await WaitUntil(() =>
                    {
                        if (!GodotObject.IsInstanceValid(go)) return true;
                        mmBtn = go._mainMenuButton ?? Assist.FindAll<NReturnToMainMenuButton>(go).FirstOrDefault();
                        return mmBtn != null && GodotObject.IsInstanceValid(mmBtn) && mmBtn.Visible && mmBtn.IsEnabled;
                    }, 20);
                    if (!NextRunWanted)
                    {
                        return;
                    }
                }
                await WaitMsResponsive(4000);
                if (!NextRunWanted)
                {
                    return;
                }
                if (GodotObject.IsInstanceValid(go) && mmBtn != null && GodotObject.IsInstanceValid(mmBtn) && mmBtn.IsEnabled && mmBtn.IsVisibleInTree())
                {
                    mmBtn.ForceClick();
                }
            }

            await WaitUntil(() => !RunManager.Instance.IsInProgress, 30);
            await Assist.Frames(25);
            if (!NextRunWanted)
            {
                return;
            }
            NMainMenu? mm = NGame.Instance?.MainMenu;
            if ((mm == null || !GodotObject.IsInstanceValid(mm) || !mm.IsVisibleInTree()) && NGame.Instance != null && GodotObject.IsInstanceValid(NGame.Instance))
            {
                await NGame.Instance.ReturnToMainMenu();
            }
            if (!await WaitUntil(() => NGame.Instance?.MainMenu is NMainMenu m && GodotObject.IsInstanceValid(m) && m.IsVisibleInTree(), 30))
            {
                LogNext("timed out waiting for main menu after game over");
                return;
            }
            await Assist.Frames(20);
            if (!NextRunWanted)
            {
                return;
            }
            mm = NGame.Instance?.MainMenu;
            if (mm != null && GodotObject.IsInstanceValid(mm) && (mm.SubmenuStack?.SubmenusOpen ?? false))
            {
                // E.g. NTimelineScreen opened for discovered epochs; never hijack player submenus.
                LogNext("main menu submenu is open after game over (e.g. Timeline); skipping auto-launch");
                return;
            }
            for (int attempt = 1; attempt <= 3 && NextRunWanted; attempt++)
            {
                if (await LaunchSoloRunOnMenuAsync())
                {
                    return;
                }
                LogNext($"no new run after attempt {attempt}");
                await WaitMsResponsive(5000 * attempt);
            }
        }
        catch (Exception e)
        {
            LogNext("post-run restart failed: " + e);
        }
        finally
        {
            _nextRunBusy = false;
        }
    }

    private static async Task<bool> LaunchSoloRunOnMenuAsync()
    {
        NMainMenu? mm = NGame.Instance?.MainMenu;
        if (mm == null || !GodotObject.IsInstanceValid(mm) || !mm.IsVisibleInTree())
        {
            return false;
        }
        if ((mm.SubmenuStack?.SubmenusOpen ?? false) || NModalContainer.Instance?.OpenModal != null)
        {
            return false;
        }

        // Safe save protection: if an existing saved run is present, resume it instead of abandoning it.
        NButton? contBtn = mm.GetNodeOrNull<NButton>("MainMenuTextButtons/ContinueButton");
        if (contBtn != null && GodotObject.IsInstanceValid(contBtn) && contBtn.Visible && contBtn.IsEnabled)
        {
            LogNext("resuming existing saved run via ContinueButton");
            contBtn.ForceClick();
            bool resumed = await WaitUntil(() =>
                (RunManager.Instance.IsInProgress && RunManager.Instance.DebugOnlyGetState()?.CurrentRoom != null && !RunManager.Instance.IsChangingRooms)
                || NModalContainer.Instance?.OpenModal != null, 45);
            await Assist.Frames(10);
            if (resumed && RunManager.Instance.IsInProgress)
            {
                return true;
            }
            LogNext("ContinueButton failed to resume saved run");
            return false;
        }

        NButton? spBtn = mm.GetNodeOrNull<NButton>("MainMenuTextButtons/SingleplayerButton");
        if (spBtn == null || !GodotObject.IsInstanceValid(spBtn) || !spBtn.Visible || !spBtn.IsEnabled)
        {
            LogNext("SingleplayerButton not available or disabled on main menu (unrevealed epochs / locked state)");
            return false;
        }
        string? targetChar = _nextCharacter;
        int targetAscCfg = _nextAscension;
        bool wantDread = _nextMode == GameMode.Dread;

        LogNext($"starting new solo run (mode={(wantDread ? "Dread" : "Standard")} char={targetChar ?? "KEEP_CURRENT"} asc={(wantDread ? "A10(Dread)" : (targetAscCfg >= 0 ? "A" + targetAscCfg : "KEEP_CURRENT"))} rotating={_nextRotating})");
        spBtn.ForceClick();

        NCharacterSelectScreen? charSel = null;
        NSingleplayerSubmenu? spSubmenu = null;
        NButton? standard = null;
        bool opened = await WaitUntil(() =>
        {
            if (!GodotObject.IsInstanceValid(mm)) return true;
            charSel = FindCharacterSelectScreen(mm);
            spSubmenu = FindSingleplayerSubmenu(mm);
            standard = spSubmenu?._standardButton
                ?? spSubmenu?.GetNodeOrNull<NButton>("%StandardButton")
                ?? mm.GetNodeOrNull<Control>("Submenus/SingleplayerSubmenu")?.GetNodeOrNull<NButton>("%StandardButton");
            return (charSel != null && GodotObject.IsInstanceValid(charSel) && charSel.Visible)
                || (standard != null && GodotObject.IsInstanceValid(standard) && standard.Visible);
        }, 15);
        if (!opened || !NextRunWanted || !GodotObject.IsInstanceValid(mm))
        {
            return false;
        }
        bool charSelVisible = charSel != null && GodotObject.IsInstanceValid(charSel) && charSel.Visible;
        if (!charSelVisible)
        {
            if (wantDread)
            {
                NButton? dreadBtn = spSubmenu?._dreadButton
                    ?? spSubmenu?.GetNodeOrNull<NButton>("%DreadButton")
                    ?? mm.GetNodeOrNull<Control>("Submenus/SingleplayerSubmenu")?.GetNodeOrNull<NButton>("%DreadButton");
                if (dreadBtn != null && GodotObject.IsInstanceValid(dreadBtn) && dreadBtn.Visible && dreadBtn.IsEnabled)
                {
                    dreadBtn.ForceClick();
                    NDreadScreen? dreadScreen = null;
                    bool dreadOpened = await WaitUntil(() =>
                    {
                        if (!GodotObject.IsInstanceValid(mm)) return true;
                        dreadScreen = FindDreadScreen(mm);
                        return dreadScreen != null && GodotObject.IsInstanceValid(dreadScreen) && dreadScreen.Visible;
                    }, 15);
                    if (!dreadOpened || !NextRunWanted || dreadScreen == null || !GodotObject.IsInstanceValid(dreadScreen))
                    {
                        return false;
                    }
                    return await LaunchDreadRunScreenAsync(dreadScreen, targetChar);
                }
                LogNext("Dread mode is locked or unavailable on SingleplayerSubmenu; no new run");
                return false;
            }
            if (standard != null && GodotObject.IsInstanceValid(standard))
            {
                standard.ForceClick();
                if (!await WaitUntil(() => !GodotObject.IsInstanceValid(mm) || (FindCharacterSelectScreen(mm)?.Visible ?? false), 15))
                {
                    return false;
                }
            }
        }
        if (!GodotObject.IsInstanceValid(mm))
        {
            return false;
        }

        NCharacterSelectScreen? screen = FindCharacterSelectScreen(mm);
        if (screen == null || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        // Wait for any pending character unlock animation on CharacterSelectScreen to finish.
        await WaitUntil(() =>
            !NextRunWanted || !GodotObject.IsInstanceValid(screen)
            || SaveManager.Instance?.Progress?.PendingCharacterUnlock == ModelId.none, 15);
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        await Assist.Frames(6);
        if (!GodotObject.IsInstanceValid(screen))
        {
            return false;
        }
        // Dismiss NAscensionSingleplayerFtue if it appeared after an unlock.
        if (NModalContainer.Instance?.OpenModal is NFtue)
        {
            await WaitUntil(() => !NextRunWanted || NModalContainer.Instance?.OpenModal is not NFtue || Assist.TryDismissFtueModal(), 5);
            await Assist.Frames(4);
        }
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        Node? container = screen.GetNodeOrNull("CharSelectButtons/ButtonContainer");
        if (container != null && GodotObject.IsInstanceValid(container) && !string.IsNullOrEmpty(targetChar))
        {
            NCharacterSelectButton? btn = Assist.FindAll<NCharacterSelectButton>(container)
                .FirstOrDefault(b => GodotObject.IsInstanceValid(b) && b.Character != null && string.Equals(b.Character.Id.Entry, targetChar, StringComparison.OrdinalIgnoreCase));
            if (btn != null && !btn.IsLocked && btn.Visible)
            {
                btn.Select();
            }
            else
            {
                LogNext($"target character '{targetChar}' is locked or unavailable; keeping current unlocked character");
            }
        }
        await Assist.Frames(8);
        if (!GodotObject.IsInstanceValid(screen))
        {
            return false;
        }
        if (screen.Lobby != null && targetAscCfg >= 0)
        {
            int targetAsc = Math.Clamp(targetAscCfg, 0, Math.Max(0, screen.Lobby.MaxAscension));
            if (screen.Lobby.Ascension != targetAsc)
            {
                screen.Lobby.SyncAscensionChange(targetAsc);
            }
        }
        await Assist.Frames(5);
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }
        NButton? confirm = screen.GetNodeOrNull<NButton>("ConfirmButton");
        if (confirm != null && GodotObject.IsInstanceValid(confirm)
            && await WaitUntil(() => !GodotObject.IsInstanceValid(confirm) || (confirm.IsEnabled && confirm.IsVisibleInTree()), 10))
        {
            if (!NextRunWanted || !GodotObject.IsInstanceValid(confirm) || !confirm.IsEnabled)
            {
                return false;
            }
            confirm.ForceClick();
            // Embark may open NAcceptTutorialsFtue (first run) or NAscensionSingleplayerFtue; dismiss cleanly via UI button.
            await WaitUntil(() =>
            {
                if (NModalContainer.Instance?.OpenModal is NFtue)
                {
                    Assist.TryDismissFtueModal();
                }
                return RunManager.Instance.IsInProgress
                    && RunManager.Instance.DebugOnlyGetState()?.CurrentRoom != null
                    && !RunManager.Instance.IsChangingRooms;
            }, 45);
            await Assist.Frames(10);
            if (RunManager.Instance.IsInProgress)
            {
                return true;
            }
        }
        return false;
    }

    private static NSingleplayerSubmenu? FindSingleplayerSubmenu(NMainMenu mm)
    {
        if (mm.SubmenuStack?.Peek() is NSingleplayerSubmenu top && GodotObject.IsInstanceValid(top))
        {
            return top;
        }
        NSingleplayerSubmenu? direct = mm.GetNodeOrNull<NSingleplayerSubmenu>("Submenus/SingleplayerSubmenu");
        if (direct != null && GodotObject.IsInstanceValid(direct))
        {
            return direct;
        }
        return Assist.FindAll<NSingleplayerSubmenu>(mm).FirstOrDefault(s => GodotObject.IsInstanceValid(s) && s.Visible);
    }

    private static NCharacterSelectScreen? FindCharacterSelectScreen(NMainMenu mm)
    {
        if (mm.SubmenuStack?.Peek() is NCharacterSelectScreen top && GodotObject.IsInstanceValid(top))
        {
            return top;
        }
        NCharacterSelectScreen? direct = mm.GetNodeOrNull<NCharacterSelectScreen>("Submenus/CharacterSelectScreen");
        if (direct != null && GodotObject.IsInstanceValid(direct))
        {
            return direct;
        }
        return Assist.FindAll<NCharacterSelectScreen>(mm).FirstOrDefault(s => GodotObject.IsInstanceValid(s) && s.Visible);
    }

    private static NDreadScreen? FindDreadScreen(NMainMenu mm)
    {
        if (mm.SubmenuStack?.Peek() is NDreadScreen top && GodotObject.IsInstanceValid(top))
        {
            return top;
        }
        NDreadScreen? direct = mm.GetNodeOrNull<NDreadScreen>("Submenus/DreadScreen");
        if (direct != null && GodotObject.IsInstanceValid(direct))
        {
            return direct;
        }
        Node? submenus = mm.GetNodeOrNull("Submenus");
        if (submenus != null && GodotObject.IsInstanceValid(submenus))
        {
            NDreadScreen? child = Assist.FindAll<NDreadScreen>(submenus).FirstOrDefault(s => GodotObject.IsInstanceValid(s) && s.Visible);
            if (child != null)
            {
                return child;
            }
        }
        return Assist.FindAll<NDreadScreen>(mm).FirstOrDefault(s => GodotObject.IsInstanceValid(s) && s.Visible);
    }

    private static async Task<bool> DismissDreadDisclaimerIfPresentAsync(NDreadScreen screen)
    {
        NDreadInfoDisclaimer? disc = Assist.FindAll<NDreadInfoDisclaimer>(screen)
            .FirstOrDefault(d => GodotObject.IsInstanceValid(d) && !d.IsQueuedForDeletion());
        if (disc == null)
        {
            return false;
        }
        NButton? okBtn = disc._confirmButton
            ?? disc.GetNodeOrNull<NButton>("%ConfirmButton")
            ?? Assist.FindAll<NDreadDisclaimerConfirmButton>(disc).FirstOrDefault(GodotObject.IsInstanceValid);
        if (okBtn != null && GodotObject.IsInstanceValid(okBtn))
        {
            await WaitUntil(() => !NextRunWanted || !GodotObject.IsInstanceValid(disc) || !GodotObject.IsInstanceValid(okBtn) || okBtn.IsEnabled, 5);
            if (!NextRunWanted)
            {
                return false;
            }
            if (GodotObject.IsInstanceValid(disc) && GodotObject.IsInstanceValid(okBtn) && okBtn.IsEnabled)
            {
                LogNext("dismissing NDreadInfoDisclaimer");
                okBtn.ForceClick();
                await WaitUntil(() => !GodotObject.IsInstanceValid(disc) || !disc.IsInsideTree() || disc.IsQueuedForDeletion(), 5);
                await Assist.Frames(4);
                return true;
            }
        }
        return false;
    }

    private static async Task<bool> LaunchDreadRunScreenAsync(NDreadScreen screen, string? targetChar)
    {
        // Wait for any pending character unlock animation to finish.
        await WaitUntil(() =>
            !NextRunWanted || !GodotObject.IsInstanceValid(screen)
            || SaveManager.Instance?.Progress?.PendingCharacterUnlock == ModelId.none, 15);
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        await Assist.Frames(6);
        if (!GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        await DismissDreadDisclaimerIfPresentAsync(screen);
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }
        if (NModalContainer.Instance?.OpenModal is NFtue)
        {
            await WaitUntil(() => !NextRunWanted || NModalContainer.Instance?.OpenModal is not NFtue || Assist.TryDismissFtueModal(), 5);
            await Assist.Frames(4);
        }
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        // Wait for any Dread win-streak / chain-break animation to complete (which disables buttons while running).
        await WaitUntil(() =>
            !NextRunWanted || !GodotObject.IsInstanceValid(screen)
            || (!screen._doingChainAnimation && screen._lobby != null), 15);
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }
        await Assist.Frames(6);
        if (!GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        // Dismiss a delayed disclaimer if it appeared while waiting.
        await DismissDreadDisclaimerIfPresentAsync(screen);
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        NCharacterSelectButton? rotBtn = screen._rotatingCharacterButton;
        NDreadBeginRotationTickbox? tickbox = screen._startRotationTickbox ?? screen.GetNodeOrNull<NDreadBeginRotationTickbox>("%RotatingTickbox");
        Control? container = screen._charButtonContainer ?? screen.GetNodeOrNull<Control>("%ButtonContainer");
        var charButtons = (container != null && GodotObject.IsInstanceValid(container)
                ? Assist.FindAll<NCharacterSelectButton>(container)
                : screen._charSelectButtons)
            .Where(b => b != null && GodotObject.IsInstanceValid(b) && !ReferenceEquals(b, rotBtn) && b.Character != null && b.Character is not RotatingCharacter)
            .ToList();

        bool wantRotating = _nextRotating;
        if (wantRotating)
        {
            if (rotBtn != null && GodotObject.IsInstanceValid(rotBtn) && rotBtn.Visible && !rotBtn.IsLocked)
            {
                if (!rotBtn.IsSelected)
                {
                    rotBtn.Select();
                }
            }
            else
            {
                if (screen._selectedButton == null || !GodotObject.IsInstanceValid(screen._selectedButton) || screen._selectedButton.IsLocked)
                {
                    NCharacterSelectButton? pick = (!string.IsNullOrEmpty(targetChar)
                            ? charButtons.FirstOrDefault(b => !b.IsLocked && b.Visible && string.Equals(b.Character!.Id.Entry, targetChar, StringComparison.OrdinalIgnoreCase))
                            : null)
                        ?? charButtons.FirstOrDefault(b => !b.IsLocked && b.Visible);
                    pick?.Select();
                }
                await Assist.Frames(4);
                if (!GodotObject.IsInstanceValid(screen))
                {
                    return false;
                }
                if (tickbox != null && GodotObject.IsInstanceValid(tickbox) && tickbox.Visible && tickbox.IsEnabled && !tickbox.IsTicked)
                {
                    tickbox.ForceClick();
                }
            }
        }
        else
        {
            NCharacterSelectButton? picked = null;
            if (!string.IsNullOrEmpty(targetChar))
            {
                picked = charButtons.FirstOrDefault(b => string.Equals(b.Character!.Id.Entry, targetChar, StringComparison.OrdinalIgnoreCase));
                if (picked != null && !picked.IsLocked && picked.Visible)
                {
                    picked.Select();
                }
                else
                {
                    LogNext($"Dread target character '{targetChar}' is locked or unavailable; keeping current unlocked character");
                    picked = null;
                }
            }
            if (picked == null
                && (screen._selectedButton == null
                    || !GodotObject.IsInstanceValid(screen._selectedButton)
                    || ReferenceEquals(screen._selectedButton, rotBtn)
                    || screen._selectedButton.Character is RotatingCharacter
                    || screen._selectedButton.IsLocked))
            {
                charButtons.FirstOrDefault(b => !b.IsLocked && b.Visible)?.Select();
            }
            await Assist.Frames(4);
            if (!GodotObject.IsInstanceValid(screen))
            {
                return false;
            }
            if (tickbox != null && GodotObject.IsInstanceValid(tickbox) && tickbox.Visible && tickbox.IsEnabled && tickbox.IsTicked)
            {
                tickbox.ForceClick();
            }
        }

        await Assist.Frames(6);
        if (!NextRunWanted || !GodotObject.IsInstanceValid(screen))
        {
            return false;
        }

        // Dread mode is fixed at Ascension 10 — never call SyncAscensionChange on NDreadScreen.
        NButton? confirm = screen._embarkButton ?? screen.GetNodeOrNull<NButton>("%ConfirmButton");
        if (confirm != null && GodotObject.IsInstanceValid(confirm)
            && await WaitUntil(() =>
            {
                if (!GodotObject.IsInstanceValid(screen) || !GodotObject.IsInstanceValid(confirm)) return true;
                return !screen._doingChainAnimation && confirm.IsEnabled && confirm.IsVisibleInTree();
            }, 15))
        {
            if (!NextRunWanted || !GodotObject.IsInstanceValid(confirm) || !confirm.IsEnabled)
            {
                return false;
            }
            confirm.ForceClick();
            await WaitUntil(() =>
            {
                if (NModalContainer.Instance?.OpenModal is NFtue)
                {
                    Assist.TryDismissFtueModal();
                }
                return RunManager.Instance.IsInProgress
                    && RunManager.Instance.DebugOnlyGetState()?.CurrentRoom != null
                    && !RunManager.Instance.IsChangingRooms;
            }, 45);
            await Assist.Frames(10);
            if (RunManager.Instance.IsInProgress)
            {
                return true;
            }
        }
        return false;
    }
}
