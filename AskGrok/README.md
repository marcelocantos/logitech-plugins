# Ask Grok

**Ask Grok** is a General action for the MX Creative Keypad. It copies the
current selection and submits it to Grok after the prelude "Please comment
on this text snippet:". The key draws the Grok spiral.

Chrome is the browser. When a tab is already on grok.com or grok.x.ai, the
action reuses it: the newest front window wins, and an active Grok tab in
that window wins over another Grok tab. That tab is brought to the front and
opened on a new chat. A new tab is opened only when Chrome has no Grok tab.

Once Chrome reports the page has loaded and the tab is still in front, the
plugin types the prompt's first letter, which moves focus to the message box,
then pastes the rest with Cmd+V and presses Return through the
Logi service. The prompt never travels in a URL, so Grok submits it without
asking for confirmation. If the tab is closed, moved, or another app comes to
the front first, nothing is pasted and the plugin log says why. With no
selection, the existing tab is focused and nothing is submitted. The previous
clipboard is restored.

The keystrokes use the permission the Logi Plugin Service already holds for
its own key actions. The helper only drives Chrome through AppleScript and
needs no Accessibility permission of its own.

## Local installation

From the repository root:

```sh
make package PLUGIN=AskGrok
make install-local PLUGIN=AskGrok
```

In Logi Options+, open **Creative Keypad → Customize Keys → General**.
Drag **Ask Grok** from the **Ask Grok** group in the Actions sidebar onto an
empty key. The install target registers the action without assigning it.

For host verification, check the loaded path and enabled state in the
service's `plugin_logs/AskGrok.log`. A physical press is what confirms the
copy and the tab switch.
