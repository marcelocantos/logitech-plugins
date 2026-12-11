# T3 Usage

**Live usage** is a General action for the MX Creative Keypad. The vertical
bars show Claude week and Fable, Codex week, Grok week, Cursor month, and
Gemini 5h and week. Bars fill from the bottom with usage, and a white line shows
the expected usage pace, matching the T3 Code chevron. Press the key
to open the existing T3 Usage charts in the default browser.

Each T3 Code provider instance gets its own set of its driver's bars, so a
second Claude account adds a second week and Fable pair beside the first. The
default instance comes first. An instance the daemon serves with a badge shows
those initials on a circle over the bottom-right of its vendor mark: the
instance's accent colour when it has one, otherwise a light neutral circle.
Extra columns narrow the bars; the marks keep their size.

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
Each backend is one T3 provider instance. `driver` (the T3 driver kind, or
`provider` when absent) picks the bar set and mark; the driver's default
instance keeps its provider name (`claude`, `codex`, ...). `badge` is painted
as served, and the plugin never derives initials itself; an empty or missing
badge draws no circle. `accent_color` (`#rrggbb`) colours the badge.
The key uses `used_percent` for fill and `band` for colour. The daemon
owns usage accounting and pace. The line uses `pace_percent` wherever the
daemon supplies it. The provider's `status`, `stale` flag and
`stale_at` deadline suppress stale usage fills. A transport failure shows
**Offline** and an invalid response shows **Feed error**. The plugin resumes showing readings when polling
succeeds again.

The press opens `http://127.0.0.1:13707/plugins/t3/app/?charts`.
For host verification, check the loaded path, enabled state and key updates
in the service's `plugin_logs/T3Usage.log`. Confirm the layout and chart
launch with a physical keypad press.

The Anthropic, OpenAI, xAI and Cursor marks come from the Jevons Android
widget's `company_*.xml` drawables. Gemini uses a four-point sparkle.
