# Runs the finished pdftool.exe the way a person would: commands typed in PowerShell, then the window.
param([string]$Exe, [string]$Screenshots)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$Exe = (Resolve-Path $Exe).Path
New-Item -ItemType Directory -Force $Screenshots | Out-Null
$Screenshots = (Resolve-Path $Screenshots).Path
$work = New-Item -ItemType Directory (Join-Path ([IO.Path]::GetTempPath()) "pdf tool $(Get-Random)")
Push-Location $work

function Check([string]$What, [bool]$Ok) {
    if (-not $Ok) { throw "FAILED: $What" }
    Write-Host "ok  $What"
}

# A one-page PDF, written by hand.
$objects = '<</Type/Catalog/Pages 2 0 R>>', '<</Type/Pages/Kids[3 0 R]/Count 1>>', '<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>'
$pdf = "%PDF-1.4`n"; $offsets = @()
for ($i = 0; $i -lt 3; $i++) { $offsets += $pdf.Length; $pdf += "$($i + 1) 0 obj`n$($objects[$i])`nendobj`n" }
$xref = $pdf.Length
$pdf += "xref`n0 4`n0000000000 65535 f `n" + (($offsets | ForEach-Object { '{0:D10} 00000 n ' -f $_ }) -join "`n") + "`ntrailer`n<</Size 4/Root 1 0 R>>`nstartxref`n$xref`n%%EOF`n"
[IO.File]::WriteAllText("$work\blank.pdf", $pdf, [Text.Encoding]::ASCII)

foreach ($n in 1..4) { & $Exe text blank.pdf "Sheet $n" --size 30 -o "p$n.pdf" | Out-Null; Check "text p$n" ($LASTEXITCODE -eq 0) }

$out = & $Exe merge p1 p2 p3.pdf p4.pdf -o 'All pages.pdf'
Check 'merge prints its result and returns 0' ($LASTEXITCODE -eq 0 -and ($out -join ' ') -match 'Merged 4 files, 4 pages')

# Unquoted lists: PowerShell splits these into separate arguments.
& $Exe extract 'All pages.pdf' 4,1-2 -o picked.pdf | Out-Null
Check 'extract with an unquoted list' ($LASTEXITCODE -eq 0 -and ((& $Exe find-text picked.pdf --page 1) -match 'Sheet 4'))
$out = & $Exe merge 'All pages.pdf:1-2,4' p1.pdf -o ranges.pdf
Check "merge with page lists ($out)" ((& $Exe info ranges.pdf)[0] -match '4 pages')
& $Exe stamp picked.pdf --name 'Jane Doe' --at 72,300 -o signed.pdf | Out-Null
Check 'stamp with an unquoted position' ($LASTEXITCODE -eq 0 -and ((& $Exe find-text signed.pdf --page last) -join ' ') -match 'Jane Doe')
& $Exe move 'All pages.pdf' 4 --to 1 -o moved.pdf | Out-Null
Check 'move' ((& $Exe find-text moved.pdf) -match 'Sheet 4')
& $Exe split 'All pages.pdf' | Out-Null
Check 'split' ((Get-ChildItem 'All pages pages').Count -eq 4)

& $Exe shape p1.pdf arrow --from 72,200 --to 300,260 --border blue -o arrow.pdf | Out-Null
Check 'shape' ($LASTEXITCODE -eq 0 -and (Test-Path arrow.pdf))
Check 'licenses' (((& $Exe licenses) -join "`n") -match 'The PDFium Authors')

& $Exe merge p1.pdf nope.pdf 2>$null | Out-Null
Check 'a failure returns 1' ($LASTEXITCODE -eq 1)
& $Exe wat 2>$null | Out-Null
Check 'a typing mistake returns 2' ($LASTEXITCODE -eq 2)

# The window, opened with a file as Explorer would.
$app = Start-Process $Exe -ArgumentList '"All pages.pdf"' -WorkingDirectory $work -PassThru
$title = ''
foreach ($i in 1..60) {
    Start-Sleep -Milliseconds 500
    $app.Refresh()
    $title = $app.MainWindowTitle
    if ($title -match 'All pages') { break }
}
Start-Sleep 2
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds
$image = [Drawing.Bitmap]::new($bounds.Width, $bounds.Height)
[Drawing.Graphics]::FromImage($image).CopyFromScreen($bounds.Location, [Drawing.Point]::Empty, $bounds.Size)
$image.Save("$Screenshots\exe-window.png")
Check "the window opens the file (title: '$title')" ($title -match 'All pages.pdf - PDF Tool')
$app.CloseMainWindow() | Out-Null
Check 'the window closes' ($app.WaitForExit(10000))
Pop-Location
Write-Host "Size: $([math]::Round((Get-Item $Exe).Length / 1MB)) MB"
exit 0
