# organize-desktops evals

These cases run against the **real** desktops, windows and tabs of the machine they run on. The
prompts allow Bash and PowerShell, and the skill runs `vd` for real: graders check that the run only
looked and proposed, but nothing technical stops a misbehaving run from moving windows or renaming tabs.

- Run them only on a machine where that would be harmless (a test VM, or a session you don't mind
  being rearranged), never next to work you care about.
- Run them with the baseline/ablation pass disabled, which would run the cases a second time without
  the skill's guidance:

  ```
  claude plugin eval . --ablation none
  ```

- Results depend on what is open: graders are written for any layout (for example, the desktop-limit
  case accepts both "already over the limit" and "fits within it"), but a run on a nearly empty
  machine tests little.
