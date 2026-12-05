# T3 Usage

**Live usage** is a General action for the MX Creative Keypad. The vertical
bars show Claude week and Fable, Codex week, Grok week, Cursor month, and
Gemini 5h and week. Bars fill from the bottom with usage, and a white dot shows
the elapsed share of the window when reset timing is available. Press the key
to open the existing T3 Usage charts in the default browser.

## Local installation

From the repository root:

```sh
make package PLUGIN=T3Usage
make install-local PLUGIN=T3Usage
```

In Logi Options+, open **Creative Keypad → Customize Keys → General**.
Drag **Live usage** from the **T3 Usage** group in the Actions sidebar onto an
empty key. The install target registers the action without assigning it.

## Daemon contract

Marcelo's `com.marcelocantos.t3-usage` LaunchAgent runs the binary from the
[t3-plugins usage project](https://github.com/marcelocantos/t3-plugins/tree/master/usage).
The plugin polls `GET http://127.0.0.1:13707/api/plan-usage` every ten seconds.
The key uses `used_percent` for fill and `band` for colour. The daemon
owns usage accounting and pace. The dot uses `resets_at` and
`limit_window_seconds`. The provider's `status`, `stale` flag and
`stale_at` deadline suppress stale readings. Missing and stale windows
show an empty track. A transport failure shows **Offline** and an invalid response shows **Feed error**. The plugin resumes showing readings when polling
succeeds again.

The press opens `http://127.0.0.1:13707/plugins/t3/app/?charts`.
For host verification, check the loaded path, enabled state and key updates
in the service's `plugin_logs/T3Usage.log`. Confirm the layout and chart
launch with a physical keypad press.

The Anthropic, OpenAI, xAI and Cursor marks come from the Jevons Android
widget's `company_*.xml` drawables. Gemini uses a four-point sparkle.
