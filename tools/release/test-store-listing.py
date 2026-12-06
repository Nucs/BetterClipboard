"""Tests of the Store listing tools: the kit's reader, its checker and the listings file generator.

The Microsoft Store shows what Partner Center was given, and Partner Center is given a file that
make-store-listing-csv.py fills from docs/store-listing.md. A mistake there is public, in five languages, so the
three scripts are run here the way a release would run them, against the repository's own kit and against small
broken copies of it:

    the repository's kit fits every limit (check-store-listing.py exits 0);
    the generator fills Partner Center's export (packaging/msix/Listing/listings-template.csv, a pristine export
    of 2026-11-13) with the kit's texts, in the right rows and columns, and leaves everything else as exported;
    pictures already uploaded for one language are copied to the others, and never a trailer;
    a text beyond a limit, a kit without one of its parts, a template of another product (other languages, another
    row number) are refused, with the exit code the scripts document and without a file written;
    the screenshots are the kit's headline frames: one picture and one capture per frame, each picture drawn from the
    kit's words and its capture (its stamp, read here without Pillow), and a frames' block that cannot be read, or
    that disagrees with the captions, is refused.

No network and nothing outside a temporary folder. Usage:  python tools/release/test-store-listing.py
Exit code 0 when every check passes, 1 otherwise (each failed check is printed with what was expected).
"""

import csv
import hashlib
import io
import json
import re
import struct
import subprocess
import sys
import tempfile
import zlib
from pathlib import Path

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE))

import store_listing  # noqa: E402  (after the path line above, on purpose)

KIT = ROOT / "docs" / "store-listing.md"
TEMPLATE = ROOT / "packaging" / "msix" / "Listing" / "listings-template.csv"
SCREENSHOTS = ROOT / "packaging" / "msix" / "Listing" / "Screenshots"
CAPTURES = ROOT / "packaging" / "msix" / "Listing" / "Captures"
CHECKER = HERE / "check-store-listing.py"
GENERATOR = HERE / "make-store-listing-csv.py"

failures = []


def check(name, condition, detail=""):
    """Records one check and prints its result.

    Args:
        name: What is being checked, as a sentence fragment.
        condition: Whether it holds.
        detail: What was found instead, shown only for a failed check.
    """
    print(("PASS  " if condition else "FAIL  ") + name + ("" if condition or not detail else f"  [{detail}]"))
    if not condition:
        failures.append(name)


def run(script, *arguments):
    """Runs one of the scripts with this Python.

    Args:
        script: The script's path.
        arguments: Its command-line arguments.

    Returns:
        (exit code, everything it printed).
    """
    done = subprocess.run([sys.executable, "-X", "utf8", str(script), *map(str, arguments)],
                          capture_output=True, text=True, encoding="utf-8")
    return done.returncode, done.stdout + done.stderr


def read_rows(path):
    """Reads a listings file.

    Args:
        path: The .csv file.

    Returns:
        Its rows as lists of cells, the header first; a byte order mark is dropped.
    """
    return list(csv.reader(io.StringIO(io.open(path, encoding="utf-8-sig", newline="").read())))


def png_text(path):
    """A PNG's text chunks, read without Pillow (CI's Python has none).

    Args:
        path: The PNG file.

    Returns:
        A dict from each tEXt or iTXt chunk's key to its text (Pillow writes iTXt for text that is not Latin-1).

    Raises:
        ValueError: When the file is not a PNG, or a chunk runs past the file's end.
    """
    data = path.read_bytes()
    if data[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(f"{path.name} is not a PNG")
    texts, at = {}, 8
    while at + 8 <= len(data):
        length, kind = struct.unpack(">I4s", data[at:at + 8])
        if at + 12 + length > len(data):
            raise ValueError(f"{path.name}: a {kind!r} chunk runs past the end of the file")
        body = data[at + 8:at + 8 + length]
        if kind == b"tEXt":
            key, _, value = body.partition(b"\0")
            texts[key.decode("latin-1")] = value.decode("latin-1")
        elif kind == b"iTXt":
            # key \0 compressed-flag method language \0 translated-key \0 text
            key, _, rest = body.partition(b"\0")
            compressed, rest = rest[0], rest[2:]
            _, _, rest = rest.partition(b"\0")
            _, _, value = rest.partition(b"\0")
            texts[key.decode("latin-1")] = (zlib.decompress(value) if compressed else value).decode("utf-8")
        elif kind == b"IEND":
            break
        at += 12 + length
    return texts


def cell(rows, field, column):
    """One cell of a listings file.

    Args:
        rows: The file's rows.
        field: The row's name in the first column.
        column: The column's name in the header row.

    Returns:
        The cell's text, or None when the row or the column is missing.
    """
    header = [name.strip().lower() for name in rows[0]]
    if column not in header:
        return None
    for row in rows[1:]:
        if row and row[0] == field:
            return row[header.index(column)]
    return None


def main():
    """Runs every check and exits with the code described above."""
    kit = store_listing.read_kit(KIT)
    codes = [listing.code for listing in kit.listings]
    check("the kit has the five languages the package declares",
          sorted(codes) == ["en-us", "es", "he", "ru", "zh-hans"], str(codes))
    check("the repository's kit fits every limit", not kit.problems(), str(kit.problems()))
    code, output = run(CHECKER)
    check("check-store-listing.py passes on the repository's kit", code == 0 and output.rstrip().endswith("ok"), output[-200:])

    # --- the screenshots: the kit's headline frames (tools/readme/store-frames.py) ---------------------------------
    # The Store gets the pictures in Screenshots. Each was drawn from the kit's words and a window capture and keeps a
    # stamp of both, so a headline changed in the kit, or a capture cut again, without the pictures drawn again shows
    # here (store-frames.py check says the same, with Pillow).
    names = [frame.name for frame in kit.frames]
    check("the kit lists a frame for every screenshot caption",
          bool(names) and all(len(listing.captions) == len(names) for listing in kit.listings), str(names))
    pictures = sorted(path.stem for path in SCREENSHOTS.glob("*.png"))
    check("the Screenshots folder holds exactly the kit's frames", pictures == names, str(pictures))
    captures = sorted(path.stem for path in CAPTURES.glob("*.png"))
    check("the Captures folder holds exactly one capture per frame", captures == names, str(captures))
    stale = []
    for frame in kit.frames:
        picture, capture = SCREENSHOTS / f"{frame.name}.png", CAPTURES / f"{frame.name}.png"
        if not picture.exists() or not capture.exists():
            continue  # named by the two checks above
        try:
            stamp = json.loads(png_text(picture).get(store_listing.FRAME_STAMP_KEY, "{}"))
        except ValueError:
            stamp = {}
        drawn_from = (stamp.get("headline"), stamp.get("line"), stamp.get("capture"))
        if drawn_from != (frame.headline, frame.line, hashlib.sha256(capture.read_bytes()).hexdigest()):
            stale.append(frame.name)
    check("every screenshot was drawn from the kit's words and its capture", not stale,
          "draw again with tools/readme/store-frames.py draw: " + ", ".join(stale))

    # --- right-to-left listings: the signs that end a Latin word stay with it -------------------------------------
    # A Hebrew Store page showed "Notepad++" as "++Notepad" (seen 2026-11-13 in a render of the listing).
    mark = store_listing.LEFT_TO_RIGHT_MARK
    keep = store_listing.keep_trailing_signs
    check("a left-to-right mark follows the signs that end a Latin word",
          keep("Notepad++, and") == "Notepad++" + mark + ", and" and keep("C#") == "C#" + mark)
    check("signs inside a word, and signs after a digit, are left alone",
          keep("Win+V") == "Win+V" and keep("C++17") == "C++17" and keep("60+") == "60+" and keep("+") == "+")
    check("finishing a text twice changes nothing", keep(keep("Notepad++ C#.")) == keep("Notepad++ C#."))
    check("the kit itself holds no invisible mark", mark not in KIT.read_text(encoding="utf-8"))
    right_to_left = [listing.code for listing in kit.listings if listing.right_to_left]
    check("Hebrew is the one right-to-left listing", right_to_left == ["he"], str(right_to_left))
    by_code = kit.by_code()
    check("its description and a feature keep \"Notepad++\" together",
          "Notepad++" + mark in by_code["he"].description
          and any("Notepad++" + mark in feature for feature in by_code["he"].features))
    check("its search terms, and every other listing, carry no mark",
          not any(mark in term for term in by_code["he"].search_terms)
          and not any(mark in text for listing in kit.listings if not listing.right_to_left
                      for text in [listing.short_description, listing.description, *listing.features, *listing.captions]))

    with tempfile.TemporaryDirectory() as folder:
        folder = Path(folder)

        # --- the generator on the pristine export -----------------------------------------------------------------
        out = folder / "import.csv"
        code, output = run(GENERATOR, "--template", TEMPLATE, "--output", out, "--screenshots", 6)
        check("the generator fills the pristine export", code == 0 and out.exists(), output[-300:])
        if out.exists():
            raw = out.read_bytes()
            check("its file starts with a byte order mark and uses CRLF, like Partner Center's own",
                  raw.startswith(b"\xef\xbb\xbf") and b"\r\n" in raw and b"\r\r\n" not in raw)
            rows = read_rows(out)
            before = read_rows(TEMPLATE)
            check("the first three columns are untouched", [r[:3] for r in rows] == [r[:3] for r in before])
            english = kit.by_code()["en-us"]
            hebrew = kit.by_code()["he"]
            check("the description is in each language's own column",
                  cell(rows, "Description", "en-us") == english.description
                  and cell(rows, "Description", "he") == hebrew.description)
            check("a description keeps its paragraphs", "\n\n" in (cell(rows, "Description", "en-us") or ""))
            hebrew_column = [name.strip().lower() for name in rows[0]].index("he")
            check("the file's left-to-right marks are all in the Hebrew column, and the description has one",
                  mark in (cell(rows, "Description", "he") or "")
                  and not any(mark in value for row in rows[1:] for index, value in enumerate(row) if index != hebrew_column))
            check("the short description is there", cell(rows, "ShortDescription", "ru") == kit.by_code()["ru"].short_description)
            check("features are in order, and the rows after the last one are empty",
                  cell(rows, "Feature1", "en-us") == english.features[0]
                  and cell(rows, f"Feature{len(english.features)}", "en-us") == english.features[-1]
                  and cell(rows, f"Feature{len(english.features) + 1}", "en-us") == "")
            check("search terms are in order", [cell(rows, f"SearchTerm{n}", "zh-hans") for n in range(1, 8)]
                  == kit.by_code()["zh-hans"].search_terms)
            check("captions follow the screenshots, and no more than asked",
                  cell(rows, "DesktopScreenshotCaption6", "es") == kit.by_code()["es"].captions[5]
                  and cell(rows, "DesktopScreenshotCaption7", "es") == "")
            check("the copyright line is in the default column only",
                  cell(rows, "CopyrightTrademarkInformation", "default") == kit.copyright
                  and cell(rows, "CopyrightTrademarkInformation", "en-us") == "")
            check("\"Developed by\" is the kit's line, in the default column only",
                  bool(kit.developed_by) and cell(rows, "DevStudio", "default") == kit.developed_by
                  and cell(rows, "DevStudio", "he") == "", repr(cell(rows, "DevStudio", "default")))
            check("the title and the release notes stay as exported",
                  cell(rows, "Title", "en-us") == cell(before, "Title", "en-us")
                  and cell(rows, "ReleaseNotes", "en-us") == cell(before, "ReleaseNotes", "en-us"))

        # Without --screenshots the captions are left alone (a listing whose pictures are not uploaded yet).
        plain = folder / "plain.csv"
        code, _ = run(GENERATOR, "--template", TEMPLATE, "--output", plain)
        check("without --screenshots no caption is written",
              code == 0 and cell(read_rows(plain), "DesktopScreenshotCaption1", "en-us") == "")

        # --- pictures uploaded for one language reach the others, trailers never ----------------------------------
        with_pictures = read_rows(TEMPLATE)
        header = [name.strip().lower() for name in with_pictures[0]]
        english_column = header.index("en-us")
        for row in with_pictures[1:]:
            if row[0] in ("DesktopScreenshot1", "StoreLogo300x300", "Trailer1"):
                row[english_column] = f"https://example.invalid/{row[0]}.png"
        pictures_template = folder / "pictures.csv"
        buffer = io.StringIO()
        csv.writer(buffer, lineterminator="\r\n").writerows(with_pictures)
        pictures_template.write_text(buffer.getvalue(), encoding="utf-8-sig", newline="")
        copied = folder / "copied.csv"
        code, output = run(GENERATOR, "--template", pictures_template, "--output", copied, "--copy-pictures-from", "en-us")
        rows = read_rows(copied) if copied.exists() else [[]]
        check("--copy-pictures-from copies screenshots and logos to every language",
              code == 0 and cell(rows, "DesktopScreenshot1", "he") == "https://example.invalid/DesktopScreenshot1.png"
              and cell(rows, "StoreLogo300x300", "zh-hans") == "https://example.invalid/StoreLogo300x300.png", output[-200:])
        check("and never a trailer", cell(rows, "Trailer1", "he") == "")
        code, output = run(GENERATOR, "--template", TEMPLATE, "--output", folder / "x.csv", "--copy-pictures-from", "fr")
        check("a language the template lacks is refused (exit 2)", code == 2 and not (folder / "x.csv").exists(), output[-200:])

        # --- a caption goes under its own picture, whatever order the pictures are in ------------------------------
        # What Partner Center did on 2026-11-13: after an import the English listing's six pictures came back in
        # another order, each with its caption, while other languages kept the kit's order. And an import that sent
        # the right order did not restore it: the order is only put right by dragging, on the listing page.
        def listing_file(name, order_of, captions=True):
            """Writes an export in which every language has six pictures, with or without their captions.

            Addresses have the shape of a real export: one listing per language, and the same picture id in every
            language that shows the picture (".../listings/<language>/listingassets/<picture>").

            Args:
                name: The file's name in the temporary folder.
                order_of: Language code -> the picture numbers (1 to 6) of that language, in its order.
                captions: Whether picture n carries the kit's caption n (the way Partner Center keeps a caption
                    with its picture), or no picture has a caption yet.

            Returns:
                The file's path.
            """
            exported = read_rows(TEMPLATE)
            header = [name_.strip().lower() for name_ in exported[0]]
            by_field = {row[0]: row for row in exported[1:] if row and row[0]}
            for language in codes:
                column = header.index(language)
                for position, picture in enumerate(order_of(language), start=1):
                    by_field[f"DesktopScreenshot{position}"][column] = (
                        f"https://example.invalid/listings/{language}/listingassets/{picture}")
                    if captions:
                        by_field[f"DesktopScreenshotCaption{position}"][column] = by_code[language].captions[picture - 1]
            return write_rows(folder / name, exported)

        def write_rows(path, rows_):
            """Writes rows as a listings file (byte order mark, CRLF) and returns the path."""
            text = io.StringIO()
            csv.writer(text, lineterminator="\r\n").writerows(rows_)
            path.write_text(text.getvalue(), encoding="utf-8-sig", newline="")
            return path

        def screenshots_of(rows_, language):
            """The six pictures of one language in a listings file, in order, as "<listing's language>/<picture>"."""
            addresses = [cell(rows_, f"DesktopScreenshot{n}", language) or "" for n in range(1, 7)]
            return [address.replace("https://example.invalid/listings/", "").replace("/listingassets/", "/")
                    for address in addresses]

        def captions_of(rows_, language):
            """The six captions of one language in a listings file, in order."""
            return [cell(rows_, f"DesktopScreenshotCaption{n}", language) for n in range(1, 7)]

        def english_first_wrong(language):
            """The order of 2026-11-13: English rearranged, every other language in the kit's order."""
            return [5, 2, 6, 3, 4, 1] if language == "en-us" else [1, 2, 3, 4, 5, 6]

        def first_six(language):
            """The kit's first six captions of one language.

            These cases build listings files with six pictures and run the generator with --screenshots 6, which
            writes six captions and empties the caption rows after them. The kit itself may hold more (eight since
            the retake of 2026-11-13); only the first six take part here.
            """
            return by_code[language].captions[:6]

        rearranged = listing_file("rearranged.csv", english_first_wrong)
        code, output = run(GENERATOR, "--template", rearranged, "--output", folder / "r1.csv", "--screenshots", 6)
        rows = read_rows(folder / "r1.csv") if (folder / "r1.csv").exists() else [[]]
        check("a language whose pictures are out of the kit's order gets each caption under its own picture",
              code == 0 and screenshots_of(rows, "en-us") == [f"en-us/{n}" for n in (5, 2, 6, 3, 4, 1)]
              and captions_of(rows, "en-us") == [by_code["en-us"].captions[n - 1] for n in (5, 2, 6, 3, 4, 1)]
              and captions_of(rows, "he") == first_six("he"), output[-300:])
        check("and the script says which language to put in order", "NOTE en-us" in output and "NOTE ru" not in output,
              output[-500:])
        code, output = run(GENERATOR, "--check", "--template", folder / "r1.csv", "--screenshots", 6)
        check("--check finds that language out of the kit's order (exit 1)",
              code == 1 and "en-us: its screenshots are not in the kit's order" in output and "5, 2, 6, 3, 4, 1" in output,
              output[-400:])

        same = listing_file("same.csv", lambda language: [1, 2, 3, 4, 5, 6])
        code, output = run(GENERATOR, "--template", same, "--output", folder / "r2.csv", "--screenshots", 6)
        rows = read_rows(folder / "r2.csv") if (folder / "r2.csv").exists() else [[]]
        check("the same pictures in the kit's order everywhere are filled without a note, each language's own addresses kept",
              code == 0 and "NOTE" not in output and screenshots_of(rows, "he") == [f"he/{n}" for n in range(1, 7)]
              and captions_of(rows, "en-us") == first_six("en-us"), output[-300:])
        code, output = run(GENERATOR, "--check", "--template", folder / "r2.csv", "--screenshots", 6)
        check("--check accepts a file that is what the kit says (exit 0)", code == 0, output[-300:])

        edited = read_rows(folder / "r2.csv")
        edited_header = [name_.strip().lower() for name_ in edited[0]]
        next(row for row in edited[1:] if row and row[0] == "Feature2")[edited_header.index("ru")] += " and more"
        code, output = run(GENERATOR, "--check", "--template", write_rows(folder / "edited.csv", edited), "--screenshots", 6)
        check("--check names a text that is not the kit's (exit 1)", code == 1 and "ru: Feature2" in output, output[-300:])

        # "Developed by" set by hand on a listing page lands in a language's own cell, which wins over the default.
        renamed = read_rows(folder / "r2.csv")
        renamed_header = [name_.strip().lower() for name_ in renamed[0]]
        next(row for row in renamed[1:] if row and row[0] == "DevStudio")[renamed_header.index("es")] = "Someone else"
        code, output = run(GENERATOR, "--check", "--template", write_rows(folder / "renamed.csv", renamed), "--screenshots", 6)
        check("--check names a language whose \"Developed by\" is not the kit's (exit 1)",
              code == 1 and "es: \"Developed by\" is not the kit's" in output and "en-us: \"Developed by\"" not in output,
              output[-300:])

        unmarked = [[value.replace(mark, "") for value in row] for row in read_rows(folder / "r2.csv")]
        code, output = run(GENERATOR, "--check", "--template", write_rows(folder / "unmarked.csv", unmarked), "--screenshots", 6)
        check("--check notices a right-to-left listing without its marks (exit 1)",
              code == 1 and "he: Description" in output and "left-to-right marks" in output, output[-300:])

        # What writing captions by position did: the kit's captions in order, over pictures in another order.
        misplaced = read_rows(folder / "r2.csv")
        misplaced_header = [name_.strip().lower() for name_ in misplaced[0]]
        column = misplaced_header.index("en-us")
        for position, picture in enumerate((5, 2, 6, 3, 4, 1), start=1):
            next(row for row in misplaced[1:] if row and row[0] == f"DesktopScreenshot{position}")[column] = (
                f"https://example.invalid/listings/en-us/listingassets/{picture}")
        write_rows(folder / "misplaced.csv", misplaced)
        code, output = run(GENERATOR, "--check", "--template", folder / "misplaced.csv", "--screenshots", 6)
        check("--check notices captions under the wrong pictures (exit 1)",
              code == 1 and "captions sit under the wrong pictures" in output, output[-300:])
        code, output = run(GENERATOR, "--template", folder / "misplaced.csv", "--output", folder / "r2b.csv", "--screenshots", 6)
        check("and the generator will not build on such a file (exit 2)",
              code == 2 and "mixed up" in output and not (folder / "r2b.csv").exists(), output[-300:])

        alike = listing_file("alike.csv", lambda language: [2, 1, 3, 4, 5, 6])
        code, output = run(GENERATOR, "--template", alike, "--output", folder / "r3.csv", "--screenshots", 6)
        rows = read_rows(folder / "r3.csv") if (folder / "r3.csv").exists() else [[]]
        check("pictures rearranged alike in every language: captions under their pictures, and a note for each",
              code == 0 and captions_of(rows, "es") == [by_code["es"].captions[n - 1] for n in (2, 1, 3, 4, 5, 6)]
              and output.count("NOTE ") == len(codes), output[-300:])

        # Another picture in one language: its third screenshot is not the others' third one.
        other = read_rows(listing_file("other.csv", lambda language: [1, 2, 3, 4, 5, 6]))
        other_header = [name_.strip().lower() for name_ in other[0]]
        next(row for row in other[1:] if row and row[0] == "DesktopScreenshot3")[other_header.index("es")] = (
            "https://example.invalid/listings/es/listingassets/77")
        code, output = run(GENERATOR, "--template", write_rows(folder / "other.csv", other), "--output", folder / "r4.csv",
                           "--screenshots", 6)
        check("languages that show different pictures are refused (exit 2)",
              code == 2 and "do not show the same pictures" in output and not (folder / "r4.csv").exists(), output[-300:])

        # Captions that contradict each other: in one language two captions sit under each other's picture.
        mixed = read_rows(listing_file("mixed.csv", lambda language: [1, 2, 3, 4, 5, 6]))
        mixed_header = [name_.strip().lower() for name_ in mixed[0]]
        first = next(row for row in mixed[1:] if row and row[0] == "DesktopScreenshotCaption1")
        second = next(row for row in mixed[1:] if row and row[0] == "DesktopScreenshotCaption2")
        column = mixed_header.index("ru")
        first[column], second[column] = second[column], first[column]
        code, output = run(GENERATOR, "--template", write_rows(folder / "mixed.csv", mixed), "--output", folder / "r5.csv",
                           "--screenshots", 6)
        check("captions that contradict each other between languages are refused (exit 2)",
              code == 2 and "mixed up" in output and not (folder / "r5.csv").exists(), output[-300:])

        # No caption anywhere, and one language in another order: nothing tells the pictures apart.
        bare = listing_file("bare.csv", english_first_wrong, captions=False)
        code, output = run(GENERATOR, "--template", bare, "--output", folder / "r6.csv", "--screenshots", 6)
        check("without captions, languages in different orders are refused (exit 2)",
              code == 2 and "--screenshots-in-order" in output and not (folder / "r6.csv").exists(), output[-300:])
        code, output = run(GENERATOR, "--template", bare, "--output", folder / "r7.csv", "--screenshots", 6,
                           "--screenshots-in-order", "he")
        rows = read_rows(folder / "r7.csv") if (folder / "r7.csv").exists() else [[]]
        check("--screenshots-in-order names a language in the kit's order, and every picture gets its caption",
              code == 0 and captions_of(rows, "en-us") == [by_code["en-us"].captions[n - 1] for n in (5, 2, 6, 3, 4, 1)]
              and captions_of(rows, "ru") == first_six("ru") and "NOTE en-us" in output, output[-300:])
        code, output = run(GENERATOR, "--template", same, "--output", folder / "r8.csv", "--screenshots-in-order", "he")
        check("--screenshots-in-order without --screenshots is refused (exit 2)", code == 2 and not (folder / "r8.csv").exists(),
              output[-300:])
        code, output = run(GENERATOR, "--template", TEMPLATE, "--output", folder / "r9.csv", "--screenshots", 6,
                           "--screenshots-in-order", "he")
        check("a language without the pictures cannot be the one in order (exit 2)",
              code == 2 and not (folder / "r9.csv").exists(), output[-300:])
        code, output = run(GENERATOR, "--check", "--template", same, "--output", folder / "r10.csv")
        check("--check writes nothing and refuses --output (exit 2)", code == 2 and not (folder / "r10.csv").exists(), output[-200:])

        # --- broken kits ---------------------------------------------------------------------------------------------
        text = KIT.read_text(encoding="utf-8")

        def broken(name, old, new):
            """Writes a copy of the kit with one replacement and returns its path; the replacement must apply."""
            assert old in text, f"the kit no longer holds {old[:40]!r}"
            path = folder / f"{name}.md"
            path.write_text(text.replace(old, new, 1), encoding="utf-8")
            return path

        long_reason = broken("long-reason", kit.justification, kit.justification + " x" * 10)
        code, output = run(CHECKER, long_reason)
        check("a justification over 500 characters fails the check (exit 1)", code == 1 and "runFullTrust" in output, output[-200:])
        code, output = run(GENERATOR, "--kit", long_reason, "--template", TEMPLATE, "--output", folder / "y.csv")
        check("and the generator writes nothing for such a kit (exit 1)", code == 1 and not (folder / "y.csv").exists(), output[-200:])

        # The notes for certification go to the Store with every release (submit-store.ps1), so the kit's check holds
        # them to Partner Center's 2,000 characters, every line break counted as two (the strict reading).
        check("a line break counts as two characters in the notes' length",
              store_listing.counted_notes_length("a\nb\r\nc") == 7, str(store_listing.counted_notes_length("a\nb\r\nc")))
        long_notes = broken("long-notes", kit.certification_notes, kit.certification_notes + " x" * 40)
        code, output = run(CHECKER, long_notes)
        check("notes for certification over 2,000 characters fail the check (exit 1)",
              code == 1 and "notes for certification over" in output, output[-200:])
        # Each "\nz" adds two characters as written and three counted, so these notes are under 2,000 as written and
        # over it counted: only the strict reading refuses them.
        room = store_listing.CERTIFICATION_NOTES_AT_MOST - store_listing.counted_notes_length(kit.certification_notes)
        extra = "\nz" * (room // 3 + 1)
        written = len(kit.certification_notes + extra)
        tight_notes = broken("tight-notes", kit.certification_notes, kit.certification_notes + extra)
        code, output = run(CHECKER, tight_notes)
        check("notes under 2,000 characters as written, but over it with line breaks counted as two, fail the check",
              written <= store_listing.CERTIFICATION_NOTES_AT_MOST and code == 1
              and "notes for certification over" in output,
              f"{written} characters as written; {output[-200:]}")

        developer_line = f"**Developed by:** `{kit.developed_by}`"
        long_developer = broken("long-developer", developer_line, f"**Developed by:** `{kit.developed_by + ' x' * 130}`")
        code, output = run(CHECKER, long_developer)
        check("a \"Developed by\" over 255 characters fails the check (exit 1)",
              code == 1 and "\"Developed by\" over 255" in output, output[-200:])

        # Optional, and the kit is the source: a kit that names nobody empties a name an earlier import left.
        with_name = read_rows(TEMPLATE)
        name_header = [name_.strip().lower() for name_ in with_name[0]]
        next(row for row in with_name[1:] if row and row[0] == "DevStudio")[name_header.index("default")] = "Old name"
        nobody = broken("nobody", developer_line + "\n", "")
        code, output = run(GENERATOR, "--kit", nobody, "--template", write_rows(folder / "with-name.csv", with_name),
                           "--output", folder / "nobody.csv")
        check("a kit without \"Developed by\" passes, and empties the field an earlier import filled",
              code == 0 and cell(read_rows(folder / "nobody.csv"), "DevStudio", "default") == ""
              and run(CHECKER, nobody)[0] == 0, output[-200:])

        long_feature = broken("long-feature", english.features[0], english.features[0] + " and more" * 30)
        code, output = run(CHECKER, long_feature)
        check("a feature over 200 characters fails the check", code == 1 and "English" in output, output[-200:])

        many_terms = broken("many-terms", ", ".join(english.search_terms), ", ".join(english.search_terms + ["one more"]))
        code, output = run(CHECKER, many_terms)
        check("an eighth search term fails the check", code == 1 and "search terms" in output, output[-200:])

        fewer_captions = broken("fewer-captions", hebrew.captions[-1] + "\n", "")
        code, output = run(CHECKER, fewer_captions)
        check("a language with fewer captions than the others fails the check", code == 1 and "captions" in output, output[-200:])

        # The frames' block: one "<file name> | <headline> | <line>" per picture, names in the pictures' order.
        block = re.search(r"\*\*Screenshot frames\*\*\s*```text\n(.*?)\n```", text, re.S)
        frame_lines = block.group(1).split("\n")
        no_line = broken("frame-no-line", frame_lines[0], frame_lines[0].rsplit("|", 1)[0])
        code, output = run(CHECKER, no_line)
        check("a frame without its line under the headline cannot be read (exit 2)",
              code == 2 and "is not '<file name> | <headline> | <line under it>'" in output, output[-200:])
        bad_name = broken("frame-bad-name", frame_lines[0], "1 Panel " + frame_lines[0][len(kit.frames[0].name):])
        code, output = run(CHECKER, bad_name)
        check("a frame's file name with a space or a capital cannot be read (exit 2)",
              code == 2 and "lower-case letters, digits and dashes" in output, output[-200:])
        fewer_frames = broken("fewer-frames", "\n" + frame_lines[-1] + "\n", "\n")
        code, output = run(CHECKER, fewer_frames)
        check("one frame fewer than there are captions fails the check (exit 1)",
              code == 1 and "another number of captions" in output, output[-200:])
        swapped = broken("frames-swapped", frame_lines[0] + "\n" + frame_lines[1], frame_lines[1] + "\n" + frame_lines[0])
        code, output = run(CHECKER, swapped)
        check("frames whose file names do not sort into their order fail the check (exit 1)",
              code == 1 and "do not sort into their order" in output, output[-200:])
        no_frames = broken("no-frames", block.group(0), "")
        code, output = run(CHECKER, no_frames)
        check("a kit without frames passes (they are optional), and lists none",
              code == 0 and "screenshot frames: none" in output and not store_listing.read_kit(no_frames).frames,
              output[-200:])

        no_sections = folder / "empty.md"
        no_sections.write_text("# nothing\n\n## 3. Listing texts\n\n## 4. Keeping it true\n", encoding="utf-8")
        code, output = run(CHECKER, no_sections)
        check("a kit without language sections cannot be read (exit 2)", code == 2, output[-200:])

        # --- templates of something else ---------------------------------------------------------------------------
        other_language = folder / "other-language.csv"
        other_language.write_text(TEMPLATE.read_text(encoding="utf-8-sig").replace(",he\n", ",fr-fr\n", 1), encoding="utf-8")
        code, output = run(GENERATOR, "--template", other_language, "--output", folder / "z.csv")
        check("a template with other languages than the kit's is refused (exit 2)",
              code == 2 and "languages" in output and not (folder / "z.csv").exists(), output[-200:])

        other_number = folder / "other-number.csv"
        other_number.write_text(TEMPLATE.read_text(encoding="utf-8-sig").replace("Description,2,Text", "Description,22,Text", 1),
                                encoding="utf-8")
        code, output = run(GENERATOR, "--template", other_number, "--output", folder / "w.csv")
        check("a template whose row numbers differ is refused (exit 2)", code == 2 and "ID" in output, output[-200:])

        not_an_export = folder / "not-an-export.csv"
        not_an_export.write_text("a,b,c\n1,2,3\n", encoding="utf-8")
        code, output = run(GENERATOR, "--template", not_an_export, "--output", folder / "v.csv")
        check("a file that is not Partner Center's export is refused (exit 2)", code == 2, output[-200:])

    print(f"{'All ' if not failures else ''}{len(failures) if failures else 'checks passed'}{' check(s) failed' if failures else ''}.")
    sys.exit(1 if failures else 0)


if __name__ == "__main__":
    main()
