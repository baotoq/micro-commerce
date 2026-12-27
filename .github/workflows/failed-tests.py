"""Writes the failed tests of TRX reports, with their errors, as Markdown."""

import sys
import xml.etree.ElementTree as ET

NS = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"

for path in sys.argv[1:]:
    try:
        results = ET.parse(path).iter(f"{NS}UnitTestResult")
    except (OSError, ET.ParseError) as error:
        print(f"No readable report: {error}")
        continue
    for result in results:
        if result.get("outcome") != "Failed":
            continue
        message = result.findtext(f".//{NS}Message") or "No message"
        stack = result.findtext(f".//{NS}StackTrace") or ""
        print(f"### {result.get('testName')}\n\n~~~text\n{message.strip()}\n\n{stack.strip()[:2000]}\n~~~\n")
