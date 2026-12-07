#!/usr/bin/env python3
"""Copy the selection and submit it in the existing grok.com tab.

The plugin sends Cmd+C after this process prints ``ready``. A selection that
changes the clipboard is submitted after a short prelude asking for comment, with
``https://grok.com/?q=``, which Grok sends on load. That navigation stays in
the Chrome tab already on grok.com.
A new tab is opened only when Chrome has none, or when Chrome cannot be
controlled. No selection focuses the existing tab and does not submit.
"""

import os
import subprocess
import sys
import time
import urllib.parse
from pathlib import Path

QUERY_LIMIT = 12000
CHROME_TIMEOUT = 8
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


def quote_query(text):
    quoted = urllib.parse.quote(text, safe="")
    if len(quoted) > QUERY_LIMIT:
        return None
    return "https://grok.com/?q=" + quoted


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

USE_TAB = r'''
local targetURL, actionKind, widText, indexText, wid, tabIndex
set targetURL to ""
set urlFile to system attribute "ASK_GROK_URL_FILE"
if urlFile is not "" then set targetURL to read POSIX file urlFile as «class utf8»
set actionKind to system attribute "ASK_GROK_MODE"
set widText to system attribute "ASK_GROK_WINDOW"
set indexText to system attribute "ASK_GROK_TAB"

if actionKind is "open" then
    if targetURL is "" then set targetURL to "https://grok.com/"
    tell application "Google Chrome"
        if (count of windows) is 0 then
            make new window with properties {URL:targetURL}
        else
            tell front window to make new tab with properties {URL:targetURL}
        end if
        activate
    end tell
    return "opened"
end if

set wid to widText as integer
set tabIndex to indexText as integer
tell application "Google Chrome"
    set index of window id wid to 1
    set active tab index of window id wid to tabIndex
    if actionKind is "submit" then set URL of tab tabIndex of window id wid to targetURL
    activate
end tell
return "reused"
'''


def find_tab():
    result = run_osascript(FIND_TAB, os.environ.copy())
    if result.returncode != 0:
        detail = (result.stderr or result.stdout or "").strip().replace("\n", " ")
        raise RuntimeError(detail or f"osascript exited {result.returncode}")
    line = result.stdout.strip()
    if line == "none" or line == "":
        return None
    window, index = line.split("|", 1)
    if not window.isdigit() or not index.isdigit():
        raise RuntimeError("unexpected tab locator")
    return window, index


def open_url(url):
    subprocess.run(["/usr/bin/open", url], check=False, timeout=5)


def use_tab(mode, url, tab):
    """mode is focus, submit, or open. url is ignored for focus."""
    env = os.environ.copy()
    env["ASK_GROK_MODE"] = mode
    env["ASK_GROK_WINDOW"] = "" if tab is None else tab[0]
    env["ASK_GROK_TAB"] = "" if tab is None else tab[1]
    path = None
    try:
        if mode == "submit":
            handle = Path(os.environ.get("TMPDIR", "/tmp")) / f"ask-grok-{os.getpid()}.txt"
            handle.write_text(url, encoding="utf-8")
            path = handle
            env["ASK_GROK_URL_FILE"] = str(handle)
        else:
            env["ASK_GROK_URL_FILE"] = ""
        result = run_osascript(USE_TAB, env)
        if result.returncode != 0:
            detail = (result.stderr or result.stdout or "").strip().replace("\n", " ")
            raise RuntimeError(detail or f"osascript exited {result.returncode}")
        outcome = result.stdout.strip()
        if outcome not in ("opened", "reused"):
            raise RuntimeError("unexpected Chrome result")
        return outcome
    finally:
        if path is not None:
            path.unlink(missing_ok=True)


def deliver(url, tab):
    mode = "submit" if tab else "open"
    try:
        return use_tab(mode, url, tab)
    except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
        open_url(url)
        detail = str(error).strip() or error.__class__.__name__
        return f"opened a new tab ({detail})"


def focus_or_open(tab):
    try:
        if tab:
            use_tab("focus", "", tab)
            return "focused the existing Grok tab"
        use_tab("open", "https://grok.com/", None)
        return "opened grok.com"
    except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
        open_url("https://grok.com/")
        detail = str(error).strip() or error.__class__.__name__
        return f"opened grok.com ({detail})"


def paste_return():
    subprocess.run(
        ["/usr/bin/osascript", "-e", 'tell application "System Events" to keystroke "v" using command down'],
        check=False, timeout=5,
    )
    time.sleep(0.15)
    subprocess.run(
        ["/usr/bin/osascript", "-e", 'tell application "System Events" to key code 36'],
        check=False, timeout=5,
    )


def paste_submit(tab, text):
    """A selection that does not fit in a URL is pasted into a fresh Grok composer."""
    home = "https://grok.com/"
    try:
        outcome = use_tab("submit" if tab else "open", home, tab)
    except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
        open_url(home)
        detail = str(error).strip() or error.__class__.__name__
        outcome = f"opened a new tab ({detail})"
    time.sleep(1.5)
    set_text(prompt(text))
    paste_return()
    return outcome


def ask():
    before, saved = snapshot()
    print("ready", flush=True)
    if sys.stdin.readline().strip() != "go":
        print("error: copy was not requested")
        return 1
    try:
        text = wait_text(before)
        tab = None
        chrome_down = None
        try:
            tab = find_tab()
        except (RuntimeError, subprocess.TimeoutExpired, OSError) as error:
            chrome_down = error
        if chrome_down is not None:
            if not text:
                open_url("https://grok.com/")
                print(f"opened grok.com ({chrome_down})")
                return 0
            url = quote_query(prompt(text))
            if url is None:
                open_url("https://grok.com/")
                time.sleep(1.5)
                set_text(prompt(text))
                paste_return()
                print(f"opened grok.com and pasted {len(text)} characters ({chrome_down})")
                return 0
            open_url(url)
            print(f"opened a new tab ({chrome_down}), submitted {len(text)} characters")
            return 0
        if not text:
            print(focus_or_open(tab))
            return 0
        url = quote_query(prompt(text))
        outcome = paste_submit(tab, text) if url is None else deliver(url, tab)
        print(f"{outcome}, submitted {len(text)} characters")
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
    assert quote_query(prompt("a b")) == "https://grok.com/?q=" + urllib.parse.quote(prompt("a b"), safe="")
    assert quote_query("a b") == "https://grok.com/?q=a%20b"
    assert quote_query("&") == "https://grok.com/?q=%26"
    assert quote_query("x" * (QUERY_LIMIT + 1)) is None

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
    print(f"self-test ok, grok tab window {tab[0]} index {tab[1]}")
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
