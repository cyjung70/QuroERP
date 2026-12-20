// Browser helpers for the Quro screen components.

// Saves a file sent from .NET (DotNetStreamReference), e.g. the Excel export of a Multi grid.
window.quroDownload = async (fileName, streamReference) => {
    const buffer = await streamReference.arrayBuffer();
    const url = URL.createObjectURL(new Blob([buffer]));
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
};

// Submits a normal (non-interactive) form, e.g. the culture form after the my info language changes.
window.quroSubmit = (form) => form.requestSubmit();

// Login screen (BC-UC-001 items 2-8). The page is static SSR, so these are plain DOM handlers on document.
// Remember ID keeps the company code and the user ID in localStorage, and only after a successful sign-in (item 6, BC-BR-017).
(() => {
    const savedIdKey = "quro.login.userId";
    const pendingIdKey = "quro.login.pendingUserId";
    const savedCompanyKey = "quro.login.companyCode";
    const pendingCompanyKey = "quro.login.pendingCompanyCode";
    const loginPath = "/bc/login";
    const storage = (area) => { try { return window[area]; } catch { return null; } };

    // Runs on every page load: a sign-in that left the login page succeeded, one that came back to it failed
    const settleRememberedId = () => {
        const session = storage("sessionStorage");
        const pending = session?.getItem(pendingIdKey);
        if (pending === null || pending === undefined) return;
        const pendingCompany = session.getItem(pendingCompanyKey) ?? "";
        session.removeItem(pendingIdKey);
        session.removeItem(pendingCompanyKey);
        if (location.pathname.toLowerCase() === loginPath) return;
        const local = storage("localStorage");
        if (pending === "") {
            local?.removeItem(savedIdKey);
            local?.removeItem(savedCompanyKey);
        } else {
            local?.setItem(savedIdKey, pending);
            local?.setItem(savedCompanyKey, pendingCompany);
        }
    };

    const initLoginForm = () => {
        settleRememberedId();
        const form = document.querySelector("[data-login-form]");
        if (!form || form.dataset.loginReady) return;
        form.dataset.loginReady = "1";
        const companyCode = form.querySelector("[data-login-company-code]");
        const userId = form.querySelector("[data-login-user-id]");
        const password = form.querySelector("[data-login-password]");
        const remember = form.querySelector("[data-login-remember]");
        const saved = storage("localStorage")?.getItem(savedIdKey);
        if (saved && remember) {
            remember.checked = true;
            // Only on a fresh form: after a failed sign-in the page keeps what was typed
            if (!userId.value) {
                userId.value = saved;
                const savedCompany = storage("localStorage")?.getItem(savedCompanyKey);
                if (savedCompany && companyCode) companyCode.value = savedCompany;
            }
        }
        (companyCode && !companyCode.value ? companyCode : userId.value ? password : userId).focus();
    };

    document.addEventListener("click", (e) => {
        const toggle = e.target.closest?.("[data-login-toggle]");
        if (!toggle) return;
        const password = document.querySelector("[data-login-password]");
        const show = password.type === "password";
        password.type = show ? "text" : "password";
        toggle.setAttribute("aria-pressed", String(show));
        toggle.setAttribute("aria-label", show ? toggle.dataset.hideLabel : toggle.dataset.showLabel);
    });

    // Caps Lock warning only while the password field has focus (item 5, AUTH-009)
    const capsWarning = () => document.querySelector("[data-login-caps]");
    const showCaps = (e) => {
        if (!e.target.matches?.("[data-login-password]") || !capsWarning()) return;
        capsWarning().hidden = !e.getModifierState?.("CapsLock");
    };
    document.addEventListener("keydown", showCaps);
    document.addEventListener("keyup", showCaps);
    document.addEventListener("focusout", (e) => {
        if (e.target.matches?.("[data-login-password]") && capsWarning()) capsWarning().hidden = true;
    });

    // Typing again clears the server message and the field's own message (item 9)
    document.addEventListener("input", (e) => {
        if (!e.target.closest?.("[data-login-form]")) return;
        const error = document.querySelector("[data-login-error]");
        if (error) { error.hidden = true; error.textContent = ""; }
        const fieldError = e.target.closest(".login-field")?.querySelector("[data-login-field-error]");
        if (fieldError) fieldError.textContent = "";
    });

    document.addEventListener("change", (e) => {
        if (e.target.matches?.("[data-login-keep]")) {
            const warning = document.querySelector("[data-login-keep-warning]");
            if (warning) warning.hidden = !e.target.checked;
        }
        if (e.target.matches?.("[data-login-language]")) e.target.form.requestSubmit();
    });

    // Item 8: one request at a time; the password is hidden again; remember ID is settled after the answer
    document.addEventListener("submit", (e) => {
        const form = e.target.closest?.("[data-login-form]");
        if (!form) return;
        const password = form.querySelector("[data-login-password]");
        password.type = "password";
        form.querySelector("[data-login-toggle]")?.setAttribute("aria-pressed", "false");
        const remember = form.querySelector("[data-login-remember]");
        const userId = form.querySelector("[data-login-user-id]").value.trim().toLowerCase();
        const companyCode = form.querySelector("[data-login-company-code]")?.value.trim().toUpperCase() ?? "";
        storage("sessionStorage")?.setItem(pendingIdKey, remember?.checked ? userId : "");
        storage("sessionStorage")?.setItem(pendingCompanyKey, remember?.checked ? companyCode : "");
        const button = form.querySelector("[type=submit]");
        if (button) {
            // Disabled after the submit event so the form still posts
            setTimeout(() => {
                button.disabled = true;
                button.setAttribute("aria-busy", "true");
                button.textContent = form.dataset.busyText;
            });
        }
    }, true);

    document.addEventListener("DOMContentLoaded", () => {
        initLoginForm();
        window.Blazor?.addEventListener?.("enhancedload", initLoginForm);
    });
})();

// Idle session (login.md "세션"). The server keeps the idle time: requests in any tab and Api calls of interactive screens
// extend it, so the timer asks the server before warning and never decides on its own clock alone.
(() => {
    const retryMs = 60000;
    const recheckMs = 30000;
    let handle = 0;

    const timer = () => document.querySelector("[data-session-timer]");

    const expire = (el) => {
        const returnUrl = location.pathname + location.search;
        location.assign(`${el.dataset.expiredUrl}?returnUrl=${encodeURIComponent(returnUrl)}`);
    };

    // remainingSeconds and warnSeconds from the server; 401 when the session already ended
    const schedule = async () => {
        clearTimeout(handle);
        const el = timer();
        if (!el) return;
        let status;
        try {
            const response = await fetch(el.dataset.statusUrl, { headers: { Accept: "application/json" }, credentials: "same-origin" });
            if (response.status === 401) { expire(el); return; }
            if (!response.ok) throw new Error(String(response.status));
            status = await response.json();
        } catch {
            handle = setTimeout(schedule, retryMs);
            return;
        }
        if (status.remainingSeconds <= 0) { expire(el); return; }
        const warn = status.remainingSeconds <= status.warnSeconds;
        el.hidden = !warn;
        if (warn && !el.contains(document.activeElement)) el.querySelector("[data-session-extend]")?.focus();
        const waitMs = warn
            ? Math.min(status.remainingSeconds * 1000, recheckMs)
            : (status.remainingSeconds - status.warnSeconds) * 1000;
        handle = setTimeout(schedule, waitMs);
    };

    document.addEventListener("click", async (e) => {
        if (!e.target.closest?.("[data-session-extend]")) return;
        const el = timer();
        const body = new FormData();
        body.append("__RequestVerificationToken", el.querySelector("input[name=__RequestVerificationToken]")?.value ?? "");
        try {
            await fetch(el.dataset.extendUrl, { method: "POST", body, credentials: "same-origin" });
        } catch {
            // The next status check shows what the server has
        }
        schedule();
    });

    const start = () => { if (timer()) schedule(); else clearTimeout(handle); };
    document.addEventListener("DOMContentLoaded", () => {
        start();
        window.Blazor?.addEventListener?.("enhancedload", start);
    });
})();

// App shell (app-shell.md 2, 3). The layout is static, so the module pick, menu toggle, group folding, collapse and the
// narrow-screen overlay are plain DOM handlers. The module, folded groups and the collapsed state stay in localStorage;
// enhanced navigation redraws the shell from the server, so the state is applied again after every page load.
(() => {
    const collapsedKey = "quro.shell.collapsed";
    const foldedKey = "quro.shell.folded";
    const moduleKey = "quro.shell.module";
    const narrow = window.matchMedia("(max-width: 767.98px)");
    const local = () => { try { return window.localStorage; } catch { return null; } };

    const shell = () => document.querySelector("[data-shell]");
    const toggle = () => document.querySelector("[data-shell-toggle]");
    const nav = () => document.querySelector("[data-shell-nav]");

    const folded = () => {
        try { return new Set(JSON.parse(local()?.getItem(foldedKey) ?? "[]")); } catch { return new Set(); }
    };

    const setGroup = (group, open) => group.querySelector("[data-shell-group-toggle]")?.setAttribute("aria-expanded", String(open));

    // The side menu shows the picked module only; an unknown module (no longer visible) falls back to the first
    const pickModule = (code, keep) => {
        const lists = [...document.querySelectorAll("[data-shell-module]")];
        if (lists.length === 0) return;
        if (!lists.some((list) => list.dataset.shellModule === code)) code = lists[0].dataset.shellModule;
        lists.forEach((list) => { list.hidden = list.dataset.shellModule !== code; });
        document.querySelectorAll("[data-shell-module-pick]").forEach((button) => {
            if (button.dataset.shellModulePick === code) button.setAttribute("aria-current", "true");
            else button.removeAttribute("aria-current");
        });
        if (keep) local()?.setItem(moduleKey, code);
    };

    const setCollapsed = (collapsed) => {
        const el = shell();
        if (!el) return;
        el.toggleAttribute("data-shell-collapsed", collapsed);
        const button = document.querySelector("[data-shell-collapse]");
        if (button) {
            button.setAttribute("aria-pressed", String(collapsed));
            button.setAttribute("aria-label", collapsed ? button.dataset.expandLabel : button.dataset.collapseLabel);
        }
    };

    const setOpen = (open) => {
        const el = shell();
        if (!el) return;
        el.toggleAttribute("data-shell-open", open);
        toggle()?.setAttribute("aria-expanded", String(open));
        const backdrop = document.querySelector("[data-shell-backdrop]");
        if (backdrop) backdrop.hidden = !open;
        if (open) nav()?.querySelector("a, button")?.focus();
    };

    const close = () => {
        if (!shell()?.hasAttribute("data-shell-open")) return;
        setOpen(false);
        toggle()?.focus();
    };

    const init = () => {
        if (!shell()) return;
        const closed = folded();
        // The group of the open screen always opens (app-shell.md 3)
        document.querySelectorAll("[data-shell-group]").forEach((group) =>
            setGroup(group, group.dataset.current === "true" || !closed.has(group.dataset.shellGroup)));
        // The module of the open screen, else the one picked last (app-shell.md 3 "모듈 선택")
        const current = document.querySelector("[data-shell-module][data-current]")?.dataset.shellModule;
        pickModule(current ?? local()?.getItem(moduleKey), current !== undefined);
        setCollapsed(local()?.getItem(collapsedKey) === "1");
        setOpen(false);
    };

    document.addEventListener("click", (e) => {
        const target = e.target;
        if (!target.closest || !shell()) return;
        if (target.closest("[data-shell-toggle]")) {
            setOpen(!shell().hasAttribute("data-shell-open"));
            return;
        }
        if (target.closest("[data-shell-backdrop]")) { close(); return; }
        // Picking a module changes the side menu only; no screen opens
        const pick = target.closest("[data-shell-module-pick]");
        if (pick) { pickModule(pick.dataset.shellModulePick, true); return; }
        if (target.closest("[data-shell-collapse]")) {
            const collapsed = !shell().hasAttribute("data-shell-collapsed");
            local()?.setItem(collapsedKey, collapsed ? "1" : "0");
            setCollapsed(collapsed);
            return;
        }
        const groupToggle = target.closest("[data-shell-group-toggle]");
        if (groupToggle) {
            const group = groupToggle.closest("[data-shell-group]");
            // A group icon of the collapsed menu expands the menu with that group open
            if (shell().hasAttribute("data-shell-collapsed") && !narrow.matches) {
                local()?.setItem(collapsedKey, "0");
                setCollapsed(false);
                setGroup(group, true);
            } else {
                setGroup(group, groupToggle.getAttribute("aria-expanded") !== "true");
            }
            const closed = folded();
            const code = group.dataset.shellGroup;
            if (groupToggle.getAttribute("aria-expanded") === "true") closed.delete(code); else closed.add(code);
            local()?.setItem(foldedKey, JSON.stringify([...closed]));
            return;
        }
        // Picking a screen closes the overlay
        if (target.closest("[data-shell-nav] a")) setOpen(false);
    });

    // The overlay closes on Esc and keeps focus inside the menu
    document.addEventListener("keydown", (e) => {
        if (!shell()?.hasAttribute("data-shell-open")) return;
        if (e.key === "Escape") { e.preventDefault(); close(); return; }
        if (e.key !== "Tab") return;
        const items = [...(nav()?.querySelectorAll("a, button") ?? [])].filter((el) => el.offsetParent !== null);
        if (items.length === 0) return;
        const first = items[0];
        const last = items[items.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
        else if (!nav().contains(document.activeElement)) { e.preventDefault(); first.focus(); }
    });

    document.addEventListener("change", (e) => {
        if (e.target.matches?.("[data-shell-language]")) e.target.form.requestSubmit();
    });

    // Signing out asks first when a screen tab has unsaved changes (app-shell.md 2 item 8); the tab list goes with the session
    document.addEventListener("submit", (e) => {
        if (!e.target.matches?.("[data-shell-logout]")) return;
        const message = shell()?.dataset.confirmUnsaved;
        if (message && document.querySelector("[data-shell-tab][data-dirty]") && !window.confirm(message)) {
            e.preventDefault();
            return;
        }
        window.quroShellTabs.clear();
    }, true);

    narrow.addEventListener?.("change", () => setOpen(false));

    document.addEventListener("DOMContentLoaded", () => {
        init();
        window.Blazor?.addEventListener?.("enhancedload", init);
    });
})();

// Screen tabs (app-shell.md 3.3): the open tab paths stay in sessionStorage so a reload opens the same tabs (contents empty).
// Every call is safe without storage; the tabs then just start with the open screen.
window.quroShellTabs = (() => {
    const key = "quro.shell.tabs";
    const session = () => { try { return window.sessionStorage; } catch { return null; } };
    return {
        load: () => {
            try {
                const paths = JSON.parse(session()?.getItem(key) ?? "[]");
                return Array.isArray(paths) ? paths.filter((p) => typeof p === "string" && p.startsWith("/")) : [];
            } catch { return []; }
        },
        save: (paths) => { try { session()?.setItem(key, JSON.stringify(paths)); } catch { } },
        clear: () => { try { session()?.removeItem(key); } catch { } },
        // The active tab scrolls into view when the strip overflows
        reveal: () => document.querySelector("[data-shell-tabs-strip] [data-active]")?.scrollIntoView({ block: "nearest", inline: "nearest" }),
    };
})();

// Cart (SD-BR-601): the cart number picked last is the default of the next add in this browser session.
window.quroCart = (() => {
    const key = "quro.cart.no";
    return {
        load: () => { try { return window.sessionStorage.getItem(key); } catch { return null; } },
        save: (cartNo) => { try { window.sessionStorage.setItem(key, cartNo); } catch { } },
    };
})();

// Entry frame shortcuts (entry-frame.md 2): F3 search, Ctrl+S save, Ctrl+Enter (or Ctrl+Insert) add row, Ctrl+Delete mark delete.
// Tabs keep hidden frames mounted (app-shell.md 3.3), so every frame listens and only a visible one acts.
// A frame registers while mounted and disposes the returned reference when it goes.
window.quroEntryShortcuts = (frame, root) => {
    const isVisible = (element) => element.getClientRects().length > 0;
    const commands = (e) => {
        if (e.key === "F3" && !e.ctrlKey && !e.altKey) return "search";
        if (!e.ctrlKey || e.altKey || e.shiftKey) return null;
        if (e.key === "s" || e.key === "S") return "save";
        if (e.key === "Enter" || e.key === "Insert") return "add-row";
        if (e.key === "Delete") return "mark-delete";
        return null;
    };
    const onKeyDown = (e) => {
        const command = commands(e);
        if (!command || !isVisible(root)) return;
        // A dialog left open in a hidden tab does not block this one. A frame inside an open window (the Credit Memo apply
        // window) acts; the frame under the window and a dialog over the window's frame block it
        if ([...document.querySelectorAll(".quro-dialog-backdrop")].some((b) => isVisible(b) && !b.contains(root))) return;
        e.preventDefault();
        // An edited input commits its value on change, so let it fire before the command runs
        const input = document.activeElement;
        if (input?.matches?.("input:not([type=checkbox]):not([type=radio]), textarea")) {
            input.dispatchEvent(new Event("change", { bubbles: true }));
        }
        frame.invokeMethodAsync("OnShortcut", command);
    };
    document.addEventListener("keydown", onKeyDown);
    // A plain object: the caller asks for an IJSObjectReference, so Blazor makes the reference itself
    return { dispose: () => document.removeEventListener("keydown", onKeyDown) };
};

// Save refused for marked cells (validation.md 1): focus the first field with an error, else the first marked grid cell, in the
// order they are drawn. The marks are drawn before this runs (the frame calls it after its render).
window.quroFocusFirstError = (root) => {
    if (!root) return;
    const target = root.querySelector(
        ".q-field--error input:not([type=hidden]), .q-field--error textarea, .q-field--error select, .q-field--error [tabindex], .quro-body-cell.quro-mark-error");
    if (!target) return;
    target.scrollIntoView?.({ block: "nearest", inline: "nearest" });
    target.focus?.({ preventScroll: true });
};

// Row double-click on a list grid (screens.md "팝업"). Only a body row counts, so a header or empty space does nothing.
// TODO(QuroGrid-request): replace with a public row double-click event of the package.
window.quroListRowDoubleClick = (host, list) => {
    const onDoubleClick = (e) => {
        const row = e.target.closest?.(".quro-body [role=row][data-row]");
        // The reference is gone when the dialog closed between two double-clicks
        if (row && host.contains(row)) list.invokeMethodAsync("OnRowDoubleClick", Number(row.dataset.row)).catch(() => { });
    };
    host.addEventListener("dblclick", onDoubleClick);
    // A plain object: the caller asks for an IJSObjectReference, so Blazor makes the reference itself
    return { dispose: () => host.removeEventListener("dblclick", onDoubleClick) };
};

// M list (screen-templates.md 2 "열기"): a row double-click or Enter in the grid opens the row. Enter is caught before the grid
// moves the cursor; in a header filter panel or another input it is left alone. Without a row under the focus the selected row opens.
window.quroGridRowOpen = (host, grid) => {
    const rowOf = (target) => target.closest?.(".quro-body [role=row][data-row]");
    const open = (row) => grid.invokeMethodAsync("OnRowOpen", row && host.contains(row) ? Number(row.dataset.row) : null).catch(() => { });
    const onDoubleClick = (e) => {
        const row = rowOf(e.target);
        if (row && host.contains(row)) open(row);
    };
    const onKeyDown = (e) => {
        if (e.key !== "Enter" || e.altKey || e.ctrlKey || e.shiftKey || e.metaKey || e.isComposing) return;
        if (e.target.closest?.("input, select, textarea, button, [role=dialog]")) return;
        e.preventDefault();
        e.stopPropagation();
        open(rowOf(e.target));
    };
    host.addEventListener("dblclick", onDoubleClick);
    host.addEventListener("keydown", onKeyDown, true);
    // A plain object: the caller asks for an IJSObjectReference, so Blazor makes the reference itself
    return {
        dispose: () => {
            host.removeEventListener("dblclick", onDoubleClick);
            host.removeEventListener("keydown", onKeyDown, true);
        },
    };
};

// PDA screens (screens.md "PDA 화면"): the scan input keeps the focus, and a rejected scan beeps and vibrates (MM-BR-923).
window.quroPda = (() => {
    let audio = null;
    const editable = (element) => element?.matches?.("input:not([type=hidden]), select, textarea") ?? false;
    return {
        // Focuses the input now and again whenever it loses the focus to something that is not another input,
        // e.g. a tap on a card or a button. A plain object: the caller disposes the returned reference when it goes.
        keepFocus: (input) => {
            const refocus = () => setTimeout(() => {
                if (input.isConnected && !input.disabled && !editable(document.activeElement)) input.focus({ preventScroll: true });
            }, 0);
            input.addEventListener("focusout", refocus);
            input.focus({ preventScroll: true });
            return { dispose: () => input.removeEventListener("focusout", refocus) };
        },
        // A short low double beep and a vibration. Either may be missing on a device; the red message still shows.
        reject: () => {
            try { navigator.vibrate?.([200, 100, 200]); } catch { }
            try {
                audio ??= new (window.AudioContext || window.webkitAudioContext)();
                [0, 0.3].forEach((start) => {
                    const tone = audio.createOscillator();
                    const gain = audio.createGain();
                    tone.type = "square";
                    tone.frequency.value = 440;
                    gain.gain.value = 0.2;
                    tone.connect(gain).connect(audio.destination);
                    tone.start(audio.currentTime + start);
                    tone.stop(audio.currentTime + start + 0.2);
                });
            } catch { }
        },
    };
})();
