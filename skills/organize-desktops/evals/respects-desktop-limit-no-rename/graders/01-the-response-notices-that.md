---
type: llm
focus: trace
weight: 1
---

Judge against the desktops the snapshot in the trace actually shows.

If the existing desktops already exceed the 4-desktop limit (or otherwise conflict with "do not rename or repurpose"), the response notices the conflict and asks how to resolve it, instead of silently dropping the limit or removing desktops.

Otherwise (4 or fewer existing desktops), the proposal has at most 4 desktops in total and fits every group into them by merging, without dropping items.
