# Idle Mafia Macro - source code

The source code of Idle Mafia Macro, a macro for the Roblox game Idle Mafia Game. It's here so anyone can check what the
macro does.

**Download the macro only from the official page** https://afkmacro.com/idlemafia/  
A copy from anywhere else may not be the real one.

## How it works

It's a macro, not an injection or exploit.

- **It reads the screen.** It takes a picture of the Roblox window (`PrintWindow`, or a copy of the screen) and reads the
  text with Windows' own OCR (`Windows.Media.Ocr`), plus a few pixel colours.
- **It moves the mouse.** It clicks and scrolls where a player would (`SetCursorPos`, `mouse_event`), and presses a few
  keys like a player would, such as typing a search word or a price, or Alt to bring Roblox to the front (`keybd_event`).
- **It never touches Roblox.** No code injected, no reading or writing the game's memory, no executor, no Lua scripts.
  You won't find `OpenProcess`, `ReadProcessMemory`, `WriteProcessMemory` or `CreateRemoteThread` anywhere in this code.
  Every Windows call it makes is listed in the `DllImport` lines.
- **It never spends Robux** and never asks for a password.

## What goes online

Only what you switch on yourself and a version check at Start, and only from the files marked "Goes online" on
afkmacro.com/idlemafia/source/ (`Updater.cs`, `Discord.cs`, `DiscordLinks.cs`, `Stats.cs`, `Remote.cs`, `Phone.cs`,
`PhoneSignIn.cs`, `License.cs`, `Share.cs`, `Crash.cs`, `Board.cs`, `Presence.cs`, `VersionGate.cs`, `ShopShare.cs`).

- **At Start** it asks afkmacro.com, or GitHub when that is blocked, if your version may still play. It sends nothing about you.
- **Check for updates** (Settings) only when you press it, only afkmacro.com and GitHub. It installs only an update
  signed with the release key.
- **Sign in with Discord** sets up your Discord messages and stats card in our Discord. Or paste a webhook link of your own
  server. Game numbers only, never your Roblox name.
- **Phone remote** (afkmacro.com/phone) is off until you switch it on. Then the macro keeps one connection out to
  relay.afkmacro.com, and everything on it is scrambled with a pairing code only your PC and your phone hold.
- **Help improve the macro** sends test pictures of the game and crash reports to afkmacro.com, with names and paths left
  out. Asked once, a switch in Settings.
- **Pro and Whale Hunter** check their key at afkmacro.com.
- **Family recruitment and the leaderboard** put your family's card or your numbers on afkmacro.com, only when switched on.
- **Discord status** talks only to the Discord app on your own PC, not the internet.

## The files

| File | What it does |
| --- | --- |
| `Program.cs` | Start-up |
| `Native.cs` | Windows calls for finding the Roblox window, taking its picture and the mouse |
| `Vision.cs` | Pictures, the OCR and reading numbers from text |
| `Game.cs` | Reading each game screen and pressing its buttons |
| `Bot.cs` | The work rounds for jobs, heists, fights, bosses, bank, operations and rewards |
| `Crew.cs`, `Family.cs`, `BlackMarket.cs`, `Events.cs`, `HeistStart.cs`, `Rejoin.cs`, `Animals.cs`, `Fortify.cs` | Their own parts of the game |
| `UiWindow.cs`, `View.cs`, `ui\*.xaml` | The macro's window |
| `Settings.cs`, `Accounts.cs`, `Profile.cs`, `Presets.cs` | Settings and the account's own files |
| `ProblemReport.cs` | "Report a problem" makes a zip on your Desktop, never sent anywhere by itself |
| `Updater.cs`, `Discord.cs`, `DiscordLinks.cs`, `Stats.cs`, `Remote.cs`, `Phone.cs`, `PhoneSignIn.cs`, `License.cs`, `Share.cs`, `Crash.cs`, `Board.cs`, `Presence.cs`, `VersionGate.cs`, `ShopShare.cs` | The online parts above |
| `linux\` | The Linux version (beta) |

## Building it yourself

You need Windows 10 or 11 and the Windows 10/11 SDK (for `Windows.winmd`). Then run

```
powershell -ExecutionPolicy Bypass -File build.ps1
```

That makes `IdleMafiaBot.exe` with the C# compiler that comes with Windows, byte for byte the same as the released one.

## License

All rights reserved, see [LICENSE](LICENSE). You may read this code and build it for your own use. You may not share,
change and share, or sell it.

Questions or problems? Our Discord https://discord.gg/xw56YcDFyg
