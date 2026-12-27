# Send a board report

A report tells us whether Probe reads your motherboard correctly. You compare five settings with your BIOS menu, change nothing, and
send the result through a GitHub form. Reports where everything matches are just as useful.

You need:

- Probe 0.2.0-beta.1 or later: download `rigprobe-win-x64.zip` from [Releases](https://github.com/vadyaravadim/rigpolice-probe/releases) and unpack it;
- administrator rights in Windows;
- a GitHub account. The report is public and shows your username;
- a phone, to photograph the list and the BIOS menu.

## 1. Get the image of your BIOS

Right-click the Start button and choose *Terminal (Admin)* or *Windows PowerShell (Admin)*. Go to the folder with `rigprobe.exe`, then run `init`.
Replace the path with yours:

```
cd "C:\path\to\rigprobe-win-x64"
.\rigprobe.exe init
```

Probe looks for the image of your installed BIOS version. If there is none, it shows the vendor's address and asks:

```
Open the browser? [y/N]
```

Type `y`, download the file, return to the terminal and press Enter. Probe finds the zip in your Downloads folder and checks it.
You are done when it prints `BIOS image:` and a path. The image is only read, never flashed. If Probe then offers to install the PawnIO
driver, press Enter to skip it: a report does not need it. Skip the `Next:` line too.

On an ASRock board Probe may say that the image does not state its version. If you are sure that you downloaded the installed version,
add `--allow-unknown-version` to this command and to the next one.

## 2. Create the report

```
.\rigprobe.exe report
```

![Output of rigprobe report: ten BIOS settings with their menu paths and values, six of them marked as not the default, followed by the start of a GitHub link](../assets/board-report-list.png)

*Real output on an MSI MAG B760M MORTAR II. The link is longer than shown.*

Photograph the list. The same text is saved to `%USERPROFILE%\rigprobe\report.txt`, so you can open it again after the restart.

## 3. Compare five settings in the BIOS

1. Restart the PC and press the key that opens the BIOS menu, usually Del or F2.
2. Find any five settings from the list. The text before `=` is the path in the menu, and `Setup` at the start is the menu itself.
   Your menu may group settings differently, so use its search if it has one.
3. Choose at least two marked `(not the default)`, if the list has them.
4. Photograph each value or write it down.
5. Leave without saving.

Skip what you cannot find: some BIOS menus hide settings that Probe can read.

## 4. Fill in the form

Back in Windows, open `report.txt`:

```
notepad $HOME\rigprobe\report.txt
```

In Command Prompt, type `notepad %USERPROFILE%\rigprobe\report.txt` instead. Copy the whole link into your browser and sign in to GitHub. The board,
the versions and the settings are already filled in.

![The GitHub form: a table of settings with an empty BIOS menu column, and the Result list with the choices All five match, Some values are wrong and Probe could not read the settings](../assets/board-report-form.png)

1. In each row that you checked, type what the BIOS menu shows into the empty place before `Yes`, `No` or `Unknown`:

   ```
   | Setup > Overclocking > Extreme Memory Profile(XMP) | Profile 1 | Profile 1 | Yes |
   ```

2. Delete the rows that you skipped.
3. Choose the **Result**. If a value differs, choose *Some values are wrong* and leave both values in the table.
4. If `report.txt` says that the link would be too long, paste the output of `bios check` from it into its field.
5. Read the form once more and press **Create**.

Do not attach the BIOS image: it belongs to the vendor. Probe itself sends nothing. Opening the link passes its contents to GitHub.

## If something goes wrong

| Message | What to do |
|---|---|
| `Run rigprobe from an elevated terminal.` | Open the terminal with *Run as administrator* |
| `There is no image of BIOS ...` | The zip is for another board or BIOS version. Download the version that the message names |
| `No BIOS image.` or `No BIOS settings: there is no image ...` | Repeat step 1 |
| `Windows is booted in legacy mode` | Probe cannot read the settings on this PC |
| `No familiar settings were found.` | Open the form from the message and pick settings with `.\rigprobe.exe bios read <image>`, where `<image>` is the path that `init` printed |

## What happens next

We check the report and update [`boards.json`](../boards.json). The [table on the site](https://rigpolice.com/system/bios-settings-reader/#boards)
is built from a copy of this file, and Probe stops warning about a verified board in its next release.

You can also open a pull request for `boards.json` yourself, with a link to your report. One board has one entry, and a new report updates it:

| Field | Value |
|---|---|
| `id` | Vendor and model in lowercase, with hyphens |
| `vendor` | `ASRock`, `ASUS`, `Gigabyte` or `MSI` |
| `model` | The model exactly as `rigprobe bios check` prints it, without the vendor |
| `bios` | The BIOS version that was checked last |
| `settings` | `verified`: five settings matched the BIOS menu. `menus`: Probe decoded the menus, but nobody compared the values. `wrong`: a value differed |
| `sensors` | `verified`: compared with another monitoring program. `untested` or `wrong` otherwise. Leave `untested` in a pull request: `verified` also needs a change in the code, so we set it |
| `revision` | Only if the vendor has separate BIOS files for board revisions |
| `report` | Link to the issue with the report, if there is one |
