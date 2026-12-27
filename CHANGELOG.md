# Changes

The section for a version becomes the notes of its GitHub release.

## 1.1.0

**New**

- **Shapes:** rectangles, squares, rounded rectangles, ellipses, circles, triangles, diamonds, lines, arrows, double arrows and angles. Each has a border color, width and style, a fill color, and an opacity.
- **Move and change them any time,** even after saving and opening the PDF again. Drag, resize, turn to any angle, copy or delete.
- **Line them up:** align edges or middles, space them evenly, and snap to each other or the middle of the page while dragging.
- **Dark mode:** the window is now dark gray. The button at the bottom right switches to light, and your choice is remembered.
- **More colors** for text and shapes, including any color you pick.
- **`pdftool shape`** draws shapes from PowerShell. `pdftool help` lists its options.

**Changed**

- **View** is now called **Select**.
- White-out also deletes shapes drawn with PDF Tool, if it covers them completely.

**Which file to download**

- **PDF-Tool-Setup-1.1.0.exe** installs it, or updates the version you have. Pick this one if you're not sure.
- **PDF-Tool-Portable-1.1.0.exe** runs without installing.

Windows may say "Windows protected your PC", because the program isn't code-signed yet. The [README](https://github.com/Nathan-Call-Tech/pdf-tool#download) covers that, checking your download, and updating.

## 1.0.1

PDF Tool is now open source under the MIT License. It works the same as 1.0.0.

- The installer and the program now carry the full licenses of the parts they contain. `pdftool licenses` prints them.

**Which file to download**

- **PDF-Tool-Setup-1.0.1.exe** installs it, just for you. Pick this one if you're not sure.
- **PDF-Tool-Portable-1.0.1.exe** runs without installing.

Windows may say "Windows protected your PC", because the program isn't code-signed yet. The [README](https://github.com/Nathan-Call-Tech/pdf-tool#download) covers that, checking your download, and updating.

## 1.0.0

The first release of PDF Tool, a Windows program for everyday PDF work. It works offline and never uploads your documents.

**What it does**

- Merge PDFs, or only some of their pages. Split, extract, reorder, rotate and delete pages.
- Add text, retype a line, and white-out.
- Sign with a typed or drawn signature stamp, with the date if you want it.
- Do most of the same from PowerShell. `pdftool help` lists the commands.

**Which file to download**

- **PDF-Tool-Setup-1.0.0.exe** installs it, just for you. Pick this one if you're not sure.
- **PDF-Tool-Portable-1.0.0.exe** runs without installing.

It needs 64-bit Windows 10 or 11. The program isn't code-signed yet, so Windows may say "Windows protected your PC". Choose **More info**, then **Run anyway**. To check your download first, compare it with `SHA256SUMS.txt`; the [README](https://github.com/Nathan-Call-Tech/pdf-tool#check-the-download-optional) shows how.

**Good to know**

- The signature is a visible stamp, not a digital certificate.
- White-out deletes the text under it when it can and warns you when it can't. Pictures are only covered and stay in the file.
- Password-protected PDFs can't be opened.
