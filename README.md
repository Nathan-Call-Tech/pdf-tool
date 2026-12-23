# PDF Tool

A Windows program for everyday PDF work: merge, split and reorder pages, change text, and add a signature stamp. One file, `pdftool.exe`. Open it for the window, or give it a command in PowerShell. It works offline and never uploads your documents.

## Get it

1. On GitHub, open **Actions → Build**, pick the latest green run on `main`, and download **pdftool** under Artifacts.
2. Unzip it and keep `pdftool.exe` anywhere you like, for example `C:\Tools\`. Nothing to install, and .NET isn't needed.
3. The first time, Windows may say "Windows protected your PC", because the program isn't code-signed. Choose **More info → Run anyway**.

To use it from any folder in PowerShell, add its folder to your PATH.

## The window

| To | Do this |
| --- | --- |
| Merge | **Merge PDFs…**, or drop files on the page list |
| Reorder | Drag pages in the list. Ctrl or Shift selects several. Alt+Up / Alt+Down also work |
| Split | **Split…** for a set of new files, **Extract…** for one file with the selected pages |
| Add text | **Add text**, click the page, type. Click away to finish |
| Change text | **Edit text**, click a line, retype it. Clear it to delete it |
| Hide something | **White-out**, drag over it |
| Sign | **Sign**, type or draw a signature, click where it goes |

Everything can be undone until you close the file. Nothing is written until you save.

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
pdftool help                                      # everything else
```

- Commands write a new file, such as `report-edited.pdf`, unless you give `-o`. Existing files are only replaced with `-f`.
- `.pdf` is optional, and files are also looked for next to `pdftool.exe`.
- Positions are in points from the top-left corner of the page. 72 points is one inch.
- Exit codes: 0 worked, 1 failed, 2 mistyped.

**Coming from `merge_pdfs.py`?** Use `pdftool merge` in place of `python merge_pdfs.py`. The options are the same.

## Good to know

- **The signature is a stamp, not a certificate.** It shows a name or drawing and the time from your PC. It doesn't prove who signed or lock the document. A drawn signature you choose to remember is stored unencrypted in `%APPDATA%\Nathan Call Tech\PDF Tool\signature.json`.
- **White-out deletes the text under it when it can, and warns you when it can't.** Pictures, and text inside some graphics, are only covered and stay in the file. Take the warning seriously before sending something private. It doesn't look at bookmarks, attachments or document properties.
- **Edit text works a line at a time.** It doesn't reflow paragraphs, and it uses the closest of three built-in fonts, not the original.
- **Scans** have no text to edit. Use White-out, then Add text.
- **Merge and Extract** turn filled-in form fields into plain text and leave out bookmarks. Typing or stamping over a form field does the same to the fields on that page.
- **To share part of a document,** use Extract or Split rather than deleting pages. They start a clean file, while a file with pages deleted can keep leftovers such as bookmarks and form values.
- **Password-protected or locked PDFs** are refused. Digitally signed ones can be changed, but that breaks their signature.

## For developers

C# on .NET 10. `src/PdfTool.Core` does the PDF work and the commands and also runs on Linux. `src/PdfTool.App` is the WPF window. Every pull request is tested on Windows, including the real window and the finished `.exe`, and the build is attached to the run.

```powershell
dotnet test
dotnet run --project src/PdfTool.App
dotnet publish src/PdfTool.App -c Release -o publish
```

- **Keep PDFsharp at 6.2.4.** From 6.5 it is AGPL or a paid license. The project file pins it.
- Don't commit real PDFs or secrets. `*.pdf` is in `.gitignore`.

Licenses of the parts used are in [THIRD-PARTY.md](THIRD-PARTY.md).
