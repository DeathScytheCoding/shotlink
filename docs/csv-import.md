# Shot list CSV import

Shotlink imports three columns in this order: shot name, notes, and minimum clips. A header is optional. The importer recognizes supported headings only when all three cells match known names. UTF-8 BOM, quoted commas, escaped quotes, and newlines inside quoted fields are supported.

For bounded import work, a CSV may contain at most 5,242,880 decoded characters, 100,000 shots, and 65,536 characters in any one field. The file is rejected as a whole if it exceeds a limit or contains malformed rows; no shots are added. Duplicate shot names are skipped case-insensitively and reported in the completion message.

To stop an import in progress, open the **Import** menu and choose **Cancel CSV import**. Cancellation before the database save leaves the project unchanged. If the save has already completed, the import result reports the saved rows.

The automated suite exercises a synthetic production-style list at the 100,000-row boundary and checks that one additional row is rejected.
