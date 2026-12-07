# Ask Grok

**Ask Grok** is a General action for the MX Creative Keypad. It copies the
current selection and submits it to Grok after the Reply ChatGPT prelude,
"Please write a draft reply to the text below:". The key draws the Grok
spiral.

Chrome is the browser. When a tab is already on grok.com or grok.x.ai, the
action reuses it: the newest front window wins, and an active Grok tab in
that window wins over another Grok tab. The tab opens
`https://grok.com/?q=` with that prelude and the selection, which Grok
submits on load. A new tab is opened only when Chrome has no Grok tab, or
when Chrome cannot be controlled. With no selection, the existing tab is focused and nothing is
submitted. The previous clipboard is restored.

A selection that does not fit in a URL is pasted into a fresh Grok composer
in that same tab.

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
