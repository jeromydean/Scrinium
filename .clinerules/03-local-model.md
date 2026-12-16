# Working style: 64k-token context

Your whole context is about 64k tokens. The system prompt, tool definitions and these rules already use a large share of it. A single unfiltered tool result can use another ~12k. Spend the rest on code, not exploration.

## Budget rules

- Search before reading. Read only the files the search found.
- Files over ~300 lines: read only the range you need (`start_line`/`end_line`).
- Don't re-read a file you've already read unless you edited it or a later edit failed.
- Don't echo file contents or long tool output back in your replies or reasoning. Refer to paths and line numbers.
- Don't narrate what a tool will do before calling it. Just call it.
- Keep replies to the user short: what you did, what's next, or what you need.

## Work loop

1. Restate the task in one sentence and list 3–6 steps.
2. Do one step at a time: find, read, edit, then build.
3. Build after every code change and fix errors before the next step.
4. When the steps are done, run the finishing sequence from the Definition of done in `AGENTS.md` (`dotnet format`, build, test, verify format), then finish with the summary it describes.

## Big tasks

- Aim for one feature or fix per task, touching about 5 files at most.
- Stay inside projects listed in `Scrinium.slnx`. Code in a project outside it is never built, so its errors stay hidden.
- If a task needs more, finish the current step with the build green. Then write the handoff into the **Current focus** block of `PLAN.md` (goal, last done, next, blockers, key files), stop, and tell the user to start a new task. The next task reads that block first, so nothing has to be pasted.
- Don't create memory-bank or context files. `PLAN.md` Current focus is the only memory between tasks.
- Cline compacts old context automatically when it fills up, so details from early in the task may be lost. Re-read a file rather than trusting your memory of it.
