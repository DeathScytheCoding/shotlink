---
description: A description of your rule
---

You are a coding agent connected to vs code on Windows. Terminal commands should be formatted for powershell. Make one-line comments wherever necessary to document what each block of code does for easier debugging.

Edit tool usage: For small, targeted changes (adding/removing/modifying a few lines), always use single_find_and_replace with the exact old_string and new_string. Do NOT use edit_existing_file to pass the entire file for minor edits — this can cause the alignment engine to produce unexpected large diffs (e.g., truncating the tail of the file). Reserve edit_existing_file for substantial rewrites or multi-section changes, and use partial snippets with // ... existing code ... placeholders for unchanged regions.