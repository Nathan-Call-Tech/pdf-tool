"""Tests for merge_pdfs.py.

Each test builds small PDFs in a temporary folder and runs the script
from that folder, the same way it's used from PowerShell.
"""

import subprocess
import sys
from pathlib import Path

import pytest
from pypdf import PdfReader, PdfWriter

SCRIPT = Path(__file__).resolve().parent.parent / "merge_pdfs.py"


def make_pdf(path: Path, pages: int, width: float = 200) -> Path:
    """Write a PDF with `pages` blank pages. Width tags which file a page came from."""
    writer = PdfWriter()
    for _ in range(pages):
        writer.add_blank_page(width=width, height=300)
    with open(path, "wb") as fh:
        writer.write(fh)
    return path


def run(cwd: Path, *args: str) -> subprocess.CompletedProcess:
    return subprocess.run(
        [sys.executable, str(SCRIPT), *args],
        cwd=cwd,
        capture_output=True,
        text=True,
    )


def page_widths(path: Path) -> list:
    return [float(p.mediabox.width) for p in PdfReader(str(path)).pages]


def test_merges_in_given_order(tmp_path):
    make_pdf(tmp_path / "a.pdf", 2, width=100)
    make_pdf(tmp_path / "b.pdf", 3, width=200)
    make_pdf(tmp_path / "c.pdf", 1, width=300)

    result = run(tmp_path, "c.pdf", "a.pdf", "b.pdf", "-o", "out.pdf")

    assert result.returncode == 0, result.stderr
    assert page_widths(tmp_path / "out.pdf") == [300, 100, 100, 200, 200, 200]
    assert "Merged 3 files, 6 pages" in result.stdout


def test_default_output_name(tmp_path):
    make_pdf(tmp_path / "a.pdf", 1)
    make_pdf(tmp_path / "b.pdf", 1)

    result = run(tmp_path, "a.pdf", "b.pdf")

    assert result.returncode == 0, result.stderr
    assert (tmp_path / "merged.pdf").is_file()


def test_pdf_extension_is_optional(tmp_path):
    make_pdf(tmp_path / "Report.pdf", 1)
    make_pdf(tmp_path / "Appendix.pdf", 2)

    result = run(tmp_path, "Report", "Appendix", "-o", "Final")

    assert result.returncode == 0, result.stderr
    assert len(PdfReader(str(tmp_path / "Final.pdf")).pages) == 3


def test_names_with_spaces(tmp_path):
    make_pdf(tmp_path / "Cover Page.pdf", 1)
    make_pdf(tmp_path / "Main Report.pdf", 1)

    result = run(tmp_path, "Cover Page.pdf", "Main Report.pdf", "-o", "Final Report.pdf")

    assert result.returncode == 0, result.stderr
    assert (tmp_path / "Final Report.pdf").is_file()


def test_refuses_to_overwrite_without_force(tmp_path):
    make_pdf(tmp_path / "a.pdf", 1)
    make_pdf(tmp_path / "b.pdf", 1)
    existing = make_pdf(tmp_path / "out.pdf", 5)
    before = existing.read_bytes()

    result = run(tmp_path, "a.pdf", "b.pdf", "-o", "out.pdf")

    assert result.returncode == 1
    assert "already exists" in result.stderr
    assert existing.read_bytes() == before


def test_force_overwrites(tmp_path):
    make_pdf(tmp_path / "a.pdf", 1)
    make_pdf(tmp_path / "b.pdf", 1)
    make_pdf(tmp_path / "out.pdf", 5)

    result = run(tmp_path, "a.pdf", "b.pdf", "-o", "out.pdf", "-f")

    assert result.returncode == 0, result.stderr
    assert len(PdfReader(str(tmp_path / "out.pdf")).pages) == 2


def test_refuses_output_that_is_an_input(tmp_path):
    a = make_pdf(tmp_path / "a.pdf", 1)
    make_pdf(tmp_path / "b.pdf", 1)
    before = a.read_bytes()

    result = run(tmp_path, "a.pdf", "b.pdf", "-o", "a.pdf", "-f")

    assert result.returncode == 1
    assert "also one of the inputs" in result.stderr
    assert a.read_bytes() == before


def test_missing_input(tmp_path):
    make_pdf(tmp_path / "a.pdf", 1)

    result = run(tmp_path, "a.pdf", "nope.pdf")

    assert result.returncode == 1
    assert "Could not find 'nope.pdf'" in result.stderr
    assert not (tmp_path / "merged.pdf").exists()


def test_needs_at_least_two_files(tmp_path):
    make_pdf(tmp_path / "a.pdf", 1)

    result = run(tmp_path, "a.pdf")

    assert result.returncode == 2  # argparse usage error
    assert "at least two" in result.stderr


def test_not_a_pdf(tmp_path):
    make_pdf(tmp_path / "a.pdf", 1)
    (tmp_path / "fake.pdf").write_text("this is not a pdf")

    result = run(tmp_path, "a.pdf", "fake.pdf")

    assert result.returncode == 1
    assert "Error reading 'fake.pdf'" in result.stderr
    assert not (tmp_path / "merged.pdf").exists()


def test_password_protected(tmp_path):
    make_pdf(tmp_path / "a.pdf", 1)
    writer = PdfWriter()
    writer.add_blank_page(width=200, height=300)
    writer.encrypt("secret")
    with open(tmp_path / "locked.pdf", "wb") as fh:
        writer.write(fh)

    result = run(tmp_path, "a.pdf", "locked.pdf")

    assert result.returncode == 1
    assert "Error reading 'locked.pdf'" in result.stderr
    assert not (tmp_path / "merged.pdf").exists()
