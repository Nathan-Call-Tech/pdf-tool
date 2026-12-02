# PDF Merge Tool

A small command-line script that merges multiple PDF files into one, in the order you list them.

## Requirements

- Python 3.9 or newer (current versions of `pypdf` need 3.9+)
- The `pypdf` library:

  ```powershell
  pip install -r requirements.txt
  ```

## Usage

Open PowerShell in the folder that contains your PDFs and run:

```powershell
python merge_pdfs.py "First.pdf" "Second.pdf" "Third.pdf" -o "Combined.pdf"
```

The files are merged in the order you list them.

### Options

| Option | Description |
| --- | --- |
| `files` | Two or more PDF file names to merge, in order. |
| `-o`, `--output` | Name of the merged file. Default: `merged.pdf`. |
| `-f`, `--force` | Overwrite the output file if it already exists. |
| `-h`, `--help` | Show help. |

### Notes

- Type the file names exactly. The `.pdf` extension is optional (`Report` works the same as `Report.pdf`).
- Put names that contain spaces in quotes.
- The script looks for each file in the current folder first, then in the folder where `merge_pdfs.py` is saved.
- If you run it from a different folder, give the full path to the script:

  ```powershell
  python "C:\path\to\PDF Merge Tool\merge_pdfs.py" a.pdf b.pdf
  ```

## Examples

Merge two files into `merged.pdf`:

```powershell
python merge_pdfs.py cover.pdf report.pdf
```

Merge three files into a named output, replacing it if it exists:

```powershell
python merge_pdfs.py cover report appendix -o "Final Report.pdf" -f
```

## Errors

The script stops with a message and creates no file when:

- An input file can't be found.
- An input file is damaged, password-protected, or not a PDF.
- The output file already exists (use `-f` to overwrite, or pick another name with `-o`).
- The output name is the same as one of the input files.

## Development

Tests live in `tests/` and run automatically on GitHub (Windows and Linux) for every push and pull request. To run them locally:

```powershell
pip install -r requirements-dev.txt
python -m pytest
```

Keep real PDFs out of the repo — `*.pdf` is in `.gitignore` so client documents can't be committed by accident.
