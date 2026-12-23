# Second Desktop

Run a Roblox macro on its own Windows desktop while you keep using your PC.

Macros take over the mouse and keyboard. Second Desktop opens another desktop in a window, with a
mouse and keyboard of its own, and starts your macro there. Your main desktop stays yours.

![The start screen: choose your macro and press Start](docs/screenshot.png)

Made for [Revolution Macro](https://revolutionmacro.com) in Bee Swarm Simulator.

# Notice
For now, you cannot use 2nd or 3rd account. The main purpose for this project is to not macro run on your main desktop.

## What you need

- Windows 11 Pro. This is the only edition it has been tested on.
- A Windows account with a password. A PIN alone is not enough.
- Roblox and your macro, installed and [tested on your main desktop](#before-you-start).

## Before you start

Get your macro working on your **main desktop** first. Second Desktop only opens the macro and presses
F1, so it cannot fix a macro that is not set up.

1. Sign in to Roblox and open the game once.
2. Open your macro and finish its setup and settings.
3. Press F1 and let it run for a few minutes. Check that it joins the game and does what you expect.
4. Stop the macro, then close it and Roblox.

Your Roblox sign-in and macro settings carry over, because both desktops use the same Windows account.

## How to use it

1. Get `SecondDesktop.exe` from the [Releases page](https://github.com/chinguneeeeeee/second-desktop-macro/releases), or [build it yourself](#build-it-yourself).
2. Open it. The first time, Windows asks for administrator approval to turn on a built-in feature.
3. Click **Browse** and choose your macro's `.exe` file. The app remembers it.
4. Press **Start**. The app opens the second desktop, opens your macro and presses F1 to start it.

Then go back to your main desktop and carry on. You can cover the window with other windows.
The second desktop is silent, so game sounds will not disturb you.

Click **Shut down** when you are done. This closes everything in the second desktop, and it asks first.

### Good to know

- Turn off sleep for long runs. Sleep stops the macro.
- Running the macro while the PC is locked has not been tested.
- Roblox and the macro can't be open on both desktops. The app offers to close them on the main one.
- "Macro running" means the macro started and is still open. It does not detect a Roblox disconnect.
- Other macros that start with F1 may work, but the app can only confirm the start with Revolution Macro.
- Check the rules of the game you play. Some Roblox games do not allow macros.

### If something goes wrong

| Problem | What to do |
|---|---|
| Windows does not accept the sign-in | Add a password in **Settings > Accounts > Sign-in options**. Use the password, not a PIN. |
| The macro opened but did not start | Click inside the second desktop and press F1. |
| Your startup apps open twice | A Windows update may have changed how they are skipped. Please open an issue. |

## How it works

```
 Main desktop                         Second desktop (child session)
┌──────────────────────┐             ┌──────────────────────────────┐
│ SecondDesktop.exe    │── shows ───>│ its own mouse and keyboard   │
│                      │             │                              │
│ Task Scheduler       │── starts ──>│ SecondDesktop.exe            │
│                      │             │   --run-macro                │
│                      │             │     1. opens the macro       │
│                      │             │     2. waits until it loads  │
│                      │             │     3. presses F1            │
└──────────────────────┘             └──────────────────────────────┘
```

1. **The desktop.** Windows gives each session one mouse pointer and one keyboard focus. The app opens a
   [child session](https://learn.microsoft.com/windows/win32/termserv/child-sessions), a Windows feature that
   adds a second session under your own account. It is shown through the Remote Desktop control
   included with Windows, so your files and settings are the same in both.
2. **Startup apps.** Windows Explorer marks each session once its startup apps have run. The app sets
   that mark early for the second desktop only, so Discord, Steam and the rest do not open twice.
   Windows does not document this mark.
3. **Starting the macro.** A temporary scheduled task runs a second copy of the app inside the new
   desktop. That copy opens the macro, waits for "Macro Loaded" in the macro's log, presses F1 once,
   and looks for "Starting Macro" to confirm it. The task is then deleted.

The app does not modify Roblox, the macro or any Windows files, and it does not hide the macro from
Roblox. It has no network code of its own and never sees your password: Windows handles the sign-in.

## Remove it

1. In a terminal opened as administrator, in the app's folder, run `.\SecondDesktop.exe --disable`.
   This turns the Windows feature off.
2. Delete the app. Its only saved setting is the macro's location, in the registry under
   `HKEY_CURRENT_USER\Software\SecondDesktop`.

## Build it yourself

Run `build.cmd`. It uses the C# compiler included with Windows, so there is nothing to install.
All the code is in `SecondDesktop.cs`.

## License

[Apache License 2.0](LICENSE). You may use, change and share this project. If you share a copy or a
modified version, you must keep the credit in [NOTICE](NOTICE), include the license, and say which files you changed.

This project is not affiliated with Roblox, Bee Swarm Simulator, Revolution Macro or Microsoft.
