# T3 Usage

**Live usage** is a General action for the MX Creative Keypad. It shows the
percentage left in the shared Codex and Claude weekly allowance windows, with
colours keyed to the daemon's pace bands. Press the key to open the existing
T3 Usage chart view in the default browser. The charts cover the other
providers, model-specific windows, history and reset times.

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
It selects each provider's model-independent `weekly` window, displays
`remaining_percent` and colours it using `band`. The daemon owns usage
accounting and pace. The key uses the provider's `status`, `stale` flag
and `stale_at` deadline to suppress stale percentages. Missing allowances
show a dash. A transport failure shows **Offline** and an invalid response
shows **Feed error**. The plugin resumes showing readings when polling
succeeds again.

The press opens `http://127.0.0.1:13707/plugins/t3/app/?charts`.
For host verification, check the loaded path, enabled state and key updates
in the service's `plugin_logs/T3Usage.log`. Confirm the layout and chart
launch with a physical keypad press.
