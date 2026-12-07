#!/usr/bin/env python3
"""Copy the selection and hand Grok's composer a prompt to paste.

The plugin sends Cmd+C after this process prints ``ready``. A selection that
changes the clipboard is framed with a short prelude and placed on the
clipboard. The Chrome tab already on grok.com is reused: it is reloaded to a
new chat and brought to the front. A new tab is opened only when Chrome has
none. Once the page has loaded and Chrome is still frontmost on that tab, this
process prints ``paste``. The plugin then sends Cmd+V and Return through the
Logi service, which already holds the keyboard permission, and answers
``pasted``. The plugin types the prompt's first letter, which moves focus to
Grok's composer, before the paste. No prompt travels in a URL, so Grok submits without asking for
confirmation. No selection focuses the existing tab and does not submit. The
previous clipboard is restored.
"""

import os
import subprocess
import sys
import time

CHROME_TIMEOUT = 8
CHROME_BUNDLE = "com.google.Chrome"
GROK_HOME = "https://grok.com/"
# How long a navigation may take before the prompt is abandoned.
LOAD_TIMEOUT = 10
# How long to wait for Chrome to report that the navigation has started.
LOAD_START_WINDOW = 2
# Grok's composer takes focus a moment after the document finishes loading.
COMPOSER_SETTLE = 0.8
# Without Chrome automation there is no load signal, so wait this long.
BLIND_LOAD_WAIT = 3.5
# Cmd+V reads the clipboard when Chrome handles the key, so keep the prompt
# there briefly after the plugin reports the keys were sent.
PASTE_HOLD = 0.4
POLL = 0.15
# Frames the selection as a complete snippet to comment on, so Grok does not
# treat a short selection as an unfinished message.
PRELUDE = "Please comment on this text snippet:\n"


def prompt(text):
    return PRELUDE + text


def is_grok(url):
    if not isinstance(url, str):
        return False
    for host in ("grok.com", "grok.x.ai"):
        for scheme in ("https", "http"):
            base = f"{scheme}://{host}"
            if url == base or url.startswith(base + "/") or url.startswith(base + "?") or url.startswith(base + "#"):
                return True
    return False


def pasteboard():
    from AppKit import NSPasteboard
    return NSPasteboard.generalPasteboard()


def snapshot():
    board = pasteboard()
    saved = []
    for item in board.pasteboardItems() or []:
        entry = []
        for kind in item.types():
            data = item.dataForType_(kind)
            if data is not None:
                entry.append((str(kind), bytes(data)))
        saved.append(entry)
    return board.changeCount(), saved


def restore(saved):
    from AppKit import NSPasteboardItem
    board = pasteboard()
    board.clearContents()
    objects = []
    for entry in saved:
        item = NSPasteboardItem.alloc().init()
        for kind, data in entry:
            item.setData_forType_(data, kind)
        objects.append(item)
    if objects:
        board.writeObjects_(objects)


def set_text(text):
    from AppKit import NSPasteboardTypeString
    board = pasteboard()
    board.clearContents()
    if not board.setString_forType_(text, NSPasteboardTypeString):
        raise RuntimeError("could not place the prompt on the clipboard")


def read_text():
    from AppKit import NSPasteboardTypeString
    value = pasteboard().stringForType_(NSPasteboardTypeString)
    if value is None:
        return None
    text = str(value)
    return text if text.strip() else None


def wait_text(before, timeout=0.6):
    deadline = time.monotonic() + timeout
    while True:
        if pasteboard().changeCount() != before:
            return read_text()
        if time.monotonic() >= deadline:
            return None
        time.sleep(0.05)


def run_osascript(source, env, timeout=CHROME_TIMEOUT):
    return subprocess.run(
        ["/usr/bin/osascript", "-"],
        input=source,
        text=True,
        capture_output=True,
        timeout=timeout,
        env=env,
        check=False,
    )


FIND_TAB = r'''
on isGrok(u)
    if u is "https://grok.com" or u starts with "https://grok.com/" or u starts with "https://grok.com?" or u starts with "https://grok.com#" then return true
    if u is "http://grok.com" or u starts with "http://grok.com/" or u starts with "http://grok.com?" or u starts with "http://grok.com#" then return true
    if u is "https://grok.x.ai" or u starts with "https://grok.x.ai/" or u starts with "https://grok.x.ai?" or u starts with "https://grok.x.ai#" then return true
    if u is "http://grok.x.ai" or u starts with "http://grok.x.ai/" or u starts with "http://grok.x.ai?" or u starts with "http://grok.x.ai#" then return true
    return false
end isGrok

tell application "Google Chrome"
    if (count of windows) is 0 then return "none"
    set bestId to 0
    set bestIndex to 0
    set bestRank to 1000000
    repeat with w in windows
        set wi to index of w
        set wid to id of w
        set activeIndex to active tab index of w
        set tabIndex to 0
        repeat with t in tabs of w
            set tabIndex to tabIndex + 1
            if my isGrok(URL of t) then
                set rank to wi * 1000 + tabIndex
                if tabIndex is activeIndex then set rank to rank - 400
                if rank < bestRank then
                    set bestRank to rank
                    set bestId to wid
                    set bestIndex to tabIndex
                end if
            end if
        end repeat
    end repeat
    if bestId is 0 then return "none"
    return (bestId as string) & "|" & (bestIndex as string)
end tell
'''

PREPARE_TAB = r'''
set actionKind to system attribute "ASK_GROK_MODE"
set widText to system attribute "ASK_GROK_WINDOW"
set indexText to system attribute "ASK_GROK_TAB"
set homeURL to system attribute "ASK_GROK_HOME"
tell application "Google Chrome"
    if actionKind is "open" then
        if (count of windows) is 0 then
            make new window
            set URL of active tab of front window to homeURL
        else
            tell front window to make new tab with properties {URL:homeURL}
        end if
        set w to front window
        set tabIndex to active tab index of w
    else
        set w to window id (widText as integer)
        set tabIndex to indexText as integer
        set index of w to 1
        set active tab index of w to tabIndex
        if actionKind is "reload" then set URL of tab tabIndex of w to homeURL
    end if
    activate
    return ((id of w) as string) & "|" & (tabIndex as string)
end tell
'''

TAB_STATE = r'''
set wid to (system attribute "ASK_GROK_WINDOW") as integer
set tabIndex to (system attribute "ASK_GROK_TAB") as integer
tell application "Google Chrome"
    set w to window id wid
    if tabIndex > (count of tabs of w) then return "gone"
    set t to tab tabIndex of w
    if loading of t then return "loading"
    if index of w is not 1 or active tab index of w is not tabIndex then return "moved"
    return "loaded|" & (URL of t)
end tell
'''


def locator(text):
    window, _, index = text.strip().partition("|")
    if not window.isdigit() or not index.isdigit():
        raise RuntimeError("unexpected tab locator")
    return window, index


def find_tab():
    result = run_osascript(FIND_TAB, os.environ.copy())
    if result.returncode != 0:
        detail = (result.stderr or result.stdout or "").strip().replace("\n", " ")
        raise RuntimeError(detail or f"osascript exited {result.returncode}")
    line = result.stdout.strip()
    if line == "none" or line == "":
        return None
    return locator(line)


def chrome(source, mode="", tab=None):
    env = os.environ.copy()
    env["ASK_GROK_MODE"] = mode
    env["ASK_GROK_WINDOW"] = "" if tab is None else tab[0]
    env["ASK_GROK_TAB"] = "" if tab is None else tab[1]
    env["ASK_GROK_HOME"] = GROK_HOME
    result = run_osascript(source, env)
    if result.returncode != 0:
        detail = (result.stderr or result.stdout or "").strip().replace("\n", " ")
        raise RuntimeError(detail or f"osascript exited {result.returncode}")
    return result.stdout.strip()


def prepare_tab(mode, tab):
    # mode is focus, reload, or open. Returns the tab that now shows Grok.
    return locator(chrome(PREPARE_TAB, mode, tab))


def chrome_frontmost():
    from AppKit import NSWorkspace
    app = NSWorkspace.sharedWorkspace().frontmostApplication()
    return app is not None and str(app.bundleIdentifier()) == CHROME_BUNDLE


def wait_loaded(tab):
    # Returns None once the tab shows Grok in front, else why it does not.
    started = time.monotonic()
    seen_loading = False
    while True:
        elapsed = time.monotonic() - started
        state = chrome(TAB_STATE, tab=tab)
        if state == "loading":
            seen_loading = True
        elif state in ("gone", "moved"):
            return f"the Grok tab was {'closed' if state == 'gone' else 'moved away from'}"
        elif state.startswith("loaded|"):
            url = state.partition("|")[2]
            if not is_grok(url):
                return f"the tab left Grok for {url}"
            if seen_loading or elapsed >= LOAD_START_WINDOW:
                return None
        else:
            raise RuntimeError(f"unexpected tab state {state!r}")
        if elapsed >= LOAD_TIMEOUT:
            return "Grok did not finish loading"
        time.sleep(POLL)


def request_paste(text):
    # Grok focuses its composer only when a plain character is typed on the
    # page; it ignores Cmd+V. The plugin types the prompt's first letter,
    # which focuses the composer and enters that letter, then pastes the rest
    # from the clipboard and presses Return.
    if not chrome_frontmost():
        return "Chrome is no longer in front"
    full = prompt(text)
    set_text(full[1:])
    print(f"paste {full[0]}", flush=True)
    reply = sys.stdin.readline().strip()
    time.sleep(PASTE_HOLD)
    if reply != "pasted":
        return f"the plugin did not paste ({reply or 'no reply'})"
    return None


def open_url(url):
    subprocess.run(["/usr/bin/open", url], check=False, timeout=5)


def focus_or_open(tab):
    try:
        if tab:
            prepare_tab("focus", tab)
            return "focused the existing Grok tab"
        prepare_tab("open", None)
        return "opened grok.com"
    except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
        open_url(GROK_HOME)
        detail = str(error).strip() or error.__class__.__name__
        return f"opened grok.com ({detail})"


def submit(tab, text):
    how = "reused the Grok tab" if tab else "opened a Grok tab"
    try:
        tab = prepare_tab("reload" if tab else "open", tab)
        problem = wait_loaded(tab)
    except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
        # Chrome cannot be driven, so open Grok and allow a fixed time to load.
        open_url(GROK_HOME)
        time.sleep(BLIND_LOAD_WAIT)
        problem = None
        how = f"opened grok.com ({str(error).strip() or error.__class__.__name__})"
    if problem is None:
        time.sleep(COMPOSER_SETTLE)
        problem = request_paste(text)
    if problem is not None:
        return f"{how}, prompt not sent: {problem}"
    return f"{how}, submitted {len(text)} characters"


def ask():
    before, saved = snapshot()
    print("ready", flush=True)
    if sys.stdin.readline().strip() != "go":
        print("error: copy was not requested")
        return 1
    try:
        text = wait_text(before)
        tab = None
        try:
            tab = find_tab()
        except (RuntimeError, subprocess.TimeoutExpired, OSError):
            tab = None
        if not text:
            print(focus_or_open(tab))
            return 0
        print(submit(tab, text))
        return 0
    finally:
        try:
            restore(saved)
        except Exception as error:
            print(f"clipboard restore failed: {error}")


def self_test():
    assert is_grok("https://grok.com/c/abc")
    assert is_grok("https://grok.com")
    assert is_grok("https://grok.x.ai/chat")
    assert not is_grok("https://grok.com.evil.example/")
    assert not is_grok("https://example.com/?q=grok.com")
    assert prompt("a b") == "Please comment on this text snippet:\na b"
    assert locator("12|3\n") == ("12", "3")
    # The lead character is typed as a key, so it must be a plain ASCII letter.
    assert PRELUDE[0].isascii() and PRELUDE[0].isalpha()

    original = read_text()
    _, saved = snapshot()
    try:
        from AppKit import NSPasteboardTypeString
        pasteboard().clearContents()
        pasteboard().setString_forType_("ask-grok-self-test", NSPasteboardTypeString)
        assert read_text() == "ask-grok-self-test"
    finally:
        restore(saved)
    if read_text() != original:
        raise SystemExit(f"clipboard restore mismatch: {read_text()!r} != {original!r}")

    tab = find_tab()
    if tab is None:
        raise SystemExit("self-test: Chrome has no grok.com tab")
    # Reads the tab without navigating it: loading, moved (not in front), or loaded.
    state = chrome(TAB_STATE, tab=tab)
    if state not in ("loading", "moved") and not state.startswith("loaded|"):
        raise SystemExit(f"self-test: unexpected tab state {state!r}")
    print(f"self-test ok, grok tab window {tab[0]} index {tab[1]}, state {state.partition('|')[0]}")
    return 0


def main():
    if "--self-test" in sys.argv:
        return self_test()
    return ask()


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as error:
        print(f"error: {error}")
        sys.exit(1)
