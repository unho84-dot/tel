# TBM-V2-R02-A package status

This package records the current R02-A implementation and its limits. It is a DEMO build that uses MockTelegramService. It does not log in to Telegram or perform real sends, deletions, or protection changes.

Verified in this package: Release build 0 warnings/errors; 41 automated tests passed; self-contained win-x64 publish; isolated copied-v2-database startup and migration through schema v5; WPF internal RenderTargetBitmap captures for five pages.

Not complete/verified: first TelegramBatchManager.exe startup error BUG-019 remains unresolved; real Windows desktop screenshot and DPI/manual UI tests; native tdjson.dll and full TDLib authorization/chat/send operations; complete Excel cell editing/undo; full schedule filters and group features; backup/restore. The native TDLib transport scaffold is not registered in the DEMO application.

Database copies, Telegram sessions, credentials, and runtime logs are intentionally excluded.
