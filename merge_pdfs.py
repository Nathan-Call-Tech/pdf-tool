"""Merge multiple PDFs into one, in the order given.

Usage:
    python merge_pdfs.py first.pdf second.pdf third.pdf
    python merge_pdfs.py first.pdf second.pdf -o combined.pdf

File names are looked up in the current folder first, then in the folder
this script lives in. The ".pdf" extension is optional.
"""

import argparse
import sys
from pathlib import Path

try:
    from pypdf import PdfWriter
except ImportError:
    sys.exit("pypdf is not installed. Run:  pip install pypdf")

SCRIPT_DIR = Path(__file__).resolve().parent


def resolve_input(name: str) -> Path:
    """Find the file by exact name in the current folder or the script folder."""
    candidates = [name] if name.lower().endswith(".pdf") else [name, name + ".pdf"]
    for base in (Path.cwd(), SCRIPT_DIR):
        for candidate in candidates:
            path = (base / candidate).resolve()
            if path.is_file():
                return path
    raise FileNotFoundError(f"Could not find '{name}' in {Path.cwd()} or {SCRIPT_DIR}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Merge PDFs in the order given.")
    parser.add_argument("files", nargs="+", help="PDF file names to merge, in order")
    parser.add_argument("-o", "--output", default="merged.pdf",
                        help="output file name (default: merged.pdf)")
    parser.add_argument("-f", "--force", action="store_true",
                        help="overwrite the output file if it already exists")
    args = parser.parse_args()

    if len(args.files) < 2:
        parser.error("give at least two PDF files to merge")

    try:
        inputs = [resolve_input(name) for name in args.files]
    except FileNotFoundError as err:
        print(f"Error: {err}", file=sys.stderr)
        return 1

    output = Path(args.output)
    if output.suffix.lower() != ".pdf":
        output = output.with_name(output.name + ".pdf")
    output = output.resolve()

    if output in inputs:
        print(f"Error: output '{output.name}' is also one of the inputs.", file=sys.stderr)
        return 1
    if output.exists() and not args.force:
        print(f"Error: '{output}' already exists. Use -f to overwrite or -o for a new name.",
              file=sys.stderr)
        return 1

    writer = PdfWriter()
    total_pages = 0
    for path in inputs:
        try:
            before = len(writer.pages)
            writer.append(str(path))
            added = len(writer.pages) - before
        except Exception as err:  # corrupt, encrypted, or not a PDF
            print(f"Error reading '{path.name}': {err}", file=sys.stderr)
            return 1
        total_pages += added
        print(f"  + {path.name} ({added} pages)")

    with open(output, "wb") as fh:
        writer.write(fh)
    writer.close()

    print(f"Merged {len(inputs)} files, {total_pages} pages -> {output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
