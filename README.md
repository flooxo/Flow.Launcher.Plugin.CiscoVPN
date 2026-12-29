# Flow Launcher Cisco VPN Plugin

Connect or disconnect Cisco AnyConnect / Cisco Secure Client from [Flow Launcher](https://www.flowlauncher.com/).

## Prerequisites

- [Flow Launcher](https://www.flowlauncher.com/)
- Cisco AnyConnect Secure Mobility Client 4.x or Cisco Secure Client 5.x, connected at least once (developed with AnyConnect 4.10)

## Installation

Unzip [the latest release](https://github.com/flooxo/Flow.Launcher.Plugin.CiscoVPN/releases) into your plugin directory (default: `%appdata%\FlowLauncher\Plugins`, or run `userdata` in Flow Launcher) and restart Flow Launcher.

## Usage

| Command                             | Action                                                  |
|-------------------------------------|---------------------------------------------------------|
| `cisco`                             | Shows both options; the one that changes the current state comes first |
| `cisco connect` or `cisco up`       | Connects to the host used last                          |
| `cisco disconnect` or `cisco down`  | Disconnects the tunnel                                  |
| `cisco login`                       | Saves your password (optional), or replaces it          |
| `cisco logout`                      | Deletes the saved password                              |

## How it works

State and disconnect use Cisco's `vpncli.exe`. It refuses to connect while the Cisco window is running, so connecting presses the Connect button of that window in the background. Cisco's windows are only shown if something goes wrong or you have to enter your password. No admin rights are needed.

## Saved password

Without `cisco login` you enter your password in Cisco's own window and the plugin never sees it.

With `cisco login` the password is kept in the Windows Credential Manager, encrypted for your Windows account and on this computer only. When connecting, the plugin fills it into Cisco's login window. It does so once per connection, and only if the window is for the host the password was saved for and has exactly one password field. A second factor still has to be confirmed by you.

Programs running under your Windows account can read saved credentials. Check whether your organization allows saving VPN passwords.

## License

MIT, see [LICENSE](LICENSE).
