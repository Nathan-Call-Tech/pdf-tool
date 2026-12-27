# PDF Tool

A Windows program for everyday PDF work: merge, split and reorder pages, change text, draw shapes and arrows, and add a signature stamp. Open it for the window, or give `pdftool` a command in PowerShell. It works offline and never uploads your documents.

## Download

Get the latest version from the [Releases page](https://github.com/Nathan-Call-Tech/pdf-tool/releases/latest). Under **Assets**, pick one:

| File | Pick it if |
| --- | --- |
| `PDF-Tool-Setup-<version>.exe` | **You're not sure.** It adds PDF Tool to the Start menu and lets PowerShell run `pdftool` from any folder. It installs just for you, so no administrator is needed |
| `PDF-Tool-Portable-<version>.exe` | You don't want to install anything, or want it on a USB drive. It's the whole program in one file |

**You need** 64-bit Windows 10 or 11 on an Intel or AMD processor. .NET is built in, so there's nothing else to install.

### Check the download (optional)

Each release has a `SHA256SUMS.txt`. In PowerShell, in your downloads folder, run this and compare the hash with the line for the same file. Capital and small letters don't matter.

```powershell
Get-FileHash .\PDF-Tool-*.exe | Format-List
```

If they differ, delete the file and download it again. Don't run it.

### "Windows protected your PC"

The program isn't code-signed yet, so Windows doesn't recognize it. If it came from the Releases page above, choose **More info → Run anyway**. Your browser may ask first; choose to keep the file. On some Windows 11 PCs, Smart App Control blocks unsigned programs and doesn't offer **Run anyway**.

### Use the portable version

Keep it anywhere, for example in `C:\Tools\`, and double-click it. To type the commands below, rename it to `pdftool.exe` and add its folder to your PATH.

### Update

PDF Tool never goes online, so it doesn't update itself. Close it, then:

- **Installed:** run the newer installer. It replaces the old version.
- **Portable:** replace the old file with the new one.

### Uninstall

- **Installed:** open **Settings → Apps → Installed apps**, find **PDF Tool** and choose **Uninstall**.
- **Portable:** delete the file.

Your PDFs stay where they are. So does a signature you chose to remember; to remove it too, delete the folder `%APPDATA%\Nathan Call Tech\PDF Tool`.

## The window

| To | Do this |
| --- | --- |
| Merge | **Merge PDFs…**, or drop files on the page list |
| Reorder | Drag pages in the list. Ctrl or Shift selects several. Alt+Up / Alt+Down also work |
| Split | **Split…** for a set of new files, **Extract…** for one file with the selected pages |
| Add text | **Add text**, click the page, type. Click away to finish |
| Change text | **Edit text**, click a line, retype it. Clear it to delete it |
| Hide something | **White-out**, drag over it |
| Draw a shape | **Shapes**, pick one, drag on the page. Shift gives equal sides or straight lines |
| Change a shape | **Select**, click it, then drag it, drag its handles, or use the bar for border, fill, opacity and angle |
| Line shapes up | Drag across several, then **Arrange**. A single shape lines up with the page |
| Sign | **Sign**, type or draw a signature, click where it goes |

Everything can be undone until you close the file. Nothing is written until you save.

The window is dark gray. **Light mode**, at the bottom right, switches it, and your choice is remembered.

**More about shapes**

- There are rectangles, squares, rounded rectangles, ellipses, circles, triangles, diamonds, lines, arrows, double arrows and angles.
- While you drag, shapes snap to each other and to the middle of the page. Hold Alt to turn that off.
- Drag the round handle to turn a shape, or type its angle. Shift turns it in steps of 15°.
- Arrow keys move the selected shapes, and Shift moves them further. Ctrl+D copies them, and Delete removes them.
- A see-through fill, such as yellow at 50%, works as a highlighter.
- You can still change shapes after saving and opening the PDF again. Other PDF programs show them as part of the page.

## Commands

```powershell
pdftool merge cover.pdf report.pdf:1-3 "Terms and Conditions" -o "Final.pdf"
pdftool split report.pdf                          # one file per page
pdftool split report.pdf --ranges "1-3;4-6"       # one file per group
pdftool extract report.pdf 1-3,7 -o short.pdf
pdftool move report.pdf 5 --to 1
pdftool delete report.pdf 2
pdftool rotate scan.pdf all --by 90
pdftool stamp contract.pdf                        # signature saved in the window
pdftool stamp contract.pdf --name "Jane Doe" --page last --at 72,600
pdftool text form.pdf "Paid" --page 1 --at 400,80 --size 18 --color red
pdftool whiteout form.pdf --page 1 --area 72,200,150,20
pdftool shape plan.pdf arrow --from 72,200 --to 300,260 --border blue --width 3
pdftool shape plan.pdf rectangle --from 72,300 --to 250,340 --fill yellow --border none --opacity 50
pdftool help                                      # everything else
```

- Commands write a new file, such as `report-edited.pdf`, unless you give `-o`. Existing files are only replaced with `-f`.
- `.pdf` is optional, and files are also looked for next to the program.
- Positions are in points from the top-left corner of the page. 72 points is one inch.
- Exit codes: 0 worked, 1 failed, 2 mistyped.

## Good to know

- **The signature is a stamp, not a certificate.** It shows a name or drawing and the time from your PC. It doesn't prove who signed or lock the document. A drawn signature you choose to remember is stored unencrypted in `%APPDATA%\Nathan Call Tech\PDF Tool\signature.json`.
- **White-out deletes the text under it when it can, and warns you when it can't.** Pictures, and text inside some graphics, are only covered and stay in the file. Take the warning seriously before sending something private. It deletes shapes drawn with PDF Tool if it covers them completely; other lines and shapes are only covered. It doesn't look at bookmarks, attachments or document properties.
- **Edit text works a line at a time.** It doesn't reflow paragraphs, and it uses the closest of three built-in fonts, not the original.
- **Scans** have no text to edit. Use White-out, then Add text.
- **Merge and Extract** turn filled-in form fields into plain text and leave out bookmarks. Typing or stamping over a form field does the same to the fields on that page.
- **To share part of a document,** use Extract or Split rather than deleting pages. They start a clean file, while a file with pages deleted can keep leftovers such as bookmarks and form values.
- **Password-protected or locked PDFs** are refused. Digitally signed ones can be changed, but that breaks their signature.

## For developers

C# on .NET 10. `src/PdfTool.Core` does the PDF work and the commands and also runs on Linux. `src/PdfTool.App` is the WPF window. Every pull request is tested on Windows, including the real window, the finished `.exe` and the installer. The build is attached to the run as **release**.

```powershell
dotnet test
dotnet run --project src/PdfTool.App
dotnet publish src/PdfTool.App -c Release -o publish
```

**To release,** raise `Version` in `Directory.Build.props`, add a section for it to [CHANGELOG.md](CHANGELOG.md), and merge to `main`. GitHub Actions tests it, builds it and publishes the release, with that section as the notes. A version that is already published is left alone.

- **Keep PDFsharp at 6.2.4.** From 6.5 it is AGPL or a paid license. The project file pins it.
- Don't commit real PDFs or secrets. `*.pdf` is in `.gitignore`.

## License

PDF Tool's own code is [MIT](LICENSE). The parts it's built on, and their licenses, are listed in [THIRD-PARTY.md](THIRD-PARTY.md). `pdftool licenses` prints them all.
