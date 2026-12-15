# AGENTS.md

Instructions for any AI coding agent working in this repository. Keep this file
agent-neutral: tool- or editor-specific guidance belongs in that agent's own
config (e.g. `.clinerules/` for Cline).

## Project

- Purpose: _TODO: one or two sentences on what this codebase does._
- Layout (create projects to match):
  - `<Name>.slnx` — solution at the repo root
  - `src/<Project>/` — production code
  - `tests/<Project>.Tests/` — xUnit test project per production project
- Shared build settings live in `Directory.Build.props`. SDK is pinned in `global.json`.

## Stack

- .NET 10, target framework `net10.0`, C# 14 (`LangVersion` latest).
- SDK pinned to 10.0.4xx by `global.json`. Newer SDKs (e.g. .NET 11) may be installed; the pin is intentional.
- Do not change the target framework, SDK version, or `global.json`.

## Commands

Run from the repo root. These work in any shell.

| Task | Command |
|---|---|
| Restore | `dotnet restore` |
| Build | `dotnet build --nologo -v q --tl:off` |
| Test (all) | `dotnet test --nologo -v q --tl:off --blame-hang-timeout 2m --blame-hang-dump-type none` |
| Test (one) | `dotnet test --nologo -v q --tl:off --blame-hang-timeout 2m --blame-hang-dump-type none --filter "FullyQualifiedName~TestName" -- RunConfiguration.TreatNoTestsAsError=true` |
| Check format | `dotnet format --verify-no-changes` |
| Fix format | `dotnet format` |
| New class library | `dotnet new classlib -n <Name> -o src/<Name>`, `dotnet sln add src/<Name>`, then delete `src/<Name>/Class1.cs` (it has no XML docs and fails the build) |
| New test project | `dotnet new xunit -n <Name>.Tests -o tests/<Name>.Tests`, `dotnet sln add tests/<Name>.Tests`, `dotnet add tests/<Name>.Tests reference src/<Name>`, then replace `UnitTest1.cs` with real tests |
| Add a package | `dotnet add <project> package <Id>`. For `Microsoft.Extensions.*` packages always add `--version 10.*` to match `net10.0` (otherwise newer 11.x packages get pulled in). |

What the flags do:
- `--tl:off` turns off the MSBuild terminal logger, so output is plain text.
- `--blame-hang-timeout` kills a test that hangs for 2 minutes and reports which one.
- `TreatNoTestsAsError` makes a filter that matches nothing fail, instead of "passing" with zero tests.

Do not run `dotnet watch` or long-running `dotnet run` servers unless asked.

**If the build breaks for reasons outside your change:**
- `NU1901`–`NU1904` means a NuGet package has a published vulnerability. Stop and report the package to the user. Don't suppress the warning or change versions yourself.
- `MSB3026`/`MSB3027`/`MSB3021` ("file is being used by another process") means a leftover build or test process is holding a file. Run `dotnet build-server shutdown` once, then build again.

## Definition of done

A task is complete only when all of these are true:

1. `dotnet build` succeeds with **0 warnings and 0 errors** (warnings are errors here).
2. `dotnet test` passes.
3. `dotnet format --verify-no-changes` passes.
4. Every behavior change has a new or updated test.

If you cannot meet one of these, say which one and why instead of claiming success.

## Code conventions

- Nullable reference types are on; do not suppress with `!` unless there is no alternative, and comment why.
- File-scoped namespaces; namespace matches folder path.
- One public type per file; file name matches the type name.
- Async methods end in `Async`, accept a `CancellationToken` where reasonable, and pass it through. No `async void` (except event handlers). No `.Result` / `.Wait()`.
- Prefer `record` / `record struct` for DTOs and value objects; `sealed` classes by default.
- Throw specific exceptions (`ArgumentNullException.ThrowIfNull`, `ArgumentException`, etc.); don't catch `Exception` without rethrowing or logging.
- Logging uses source-generated `[LoggerMessage]` methods. The analyzers reject `_logger.LogInformation(...)` (CA1848, CA1873). Make the class `partial` and add:
  `[LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderId} paid")] private static partial void LogOrderPaid(ILogger logger, Guid orderId);`
  Then call `LogOrderPaid(_logger, id);`.
- Keep public APIs documented with `///` XML comments.
- Follow `.editorconfig`; let `dotnet format` decide formatting.

## Design for testability

Write code so every class can be unit-tested without touching the outside world.

- **Constructor injection only.** Each dependency is a `private readonly` field set by the constructor, with `ArgumentNullException.ThrowIfNull`. No service locators, no `static` mutable state, and no `new` of a service inside another service.
- **Put interfaces at the boundaries**, not on every class:

  | Boundary | Use this abstraction |
  |---|---|
  | time | `TimeProvider` (never `DateTime.Now` / `UtcNow`) |
  | randomness, GUIDs | a small interface, e.g. `IIdGenerator` |
  | files, environment | a small interface such as `IFileStore` |
  | HTTP | `HttpClient` from `IHttpClientFactory` or a typed client |
  | database | a repository interface |
  | other external services | an interface named for what it does |
  | logging | `ILogger<T>` with `[LoggerMessage]` methods (see Code conventions) |
  | configuration | `IOptions<T>` |

  Pure logic (calculations, mapping, validation) stays in concrete classes and is tested directly, without mocks.
- **Keep interfaces small:** one role each, named for what callers need (`IOrderRepository`, not `IOrderManager`). An interface used by tests is `public`.
- **Keep side effects at the edges.** Make decisions in pure methods that return values, and keep the I/O in a thin outer layer. This keeps most tests mock-free.
- **One composition root.** Services are registered with `Microsoft.Extensions.DependencyInjection` in one place per app (e.g. `Program.cs` or an `AddXxx(this IServiceCollection)` extension). Libraries expose that extension and don't build containers themselves.

## Tests

- xUnit. Test names: `MethodName_Scenario_ExpectedResult`.
- Use `[Fact]` for a single case. For one behavior across several inputs, use `[Theory]` with `[InlineData(...)]` (or `[MemberData]` for complex values) instead of copying tests.
- Assert with xUnit's built-in `Assert` (`Assert.Equal`, `Assert.ThrowsAsync<T>`, `Assert.Collection`, …). Don't add assertion libraries such as FluentAssertions or Shouldly.
- Arrange / Act / Assert, one behavior per test. Cover the normal case, at least one edge case (empty, null, zero, boundary), and each error path the code throws.
- **Mocks: Moq** (`dotnet add tests/<Name>.Tests package Moq`).
  - Mock interfaces only, never concrete classes or records.
  - `var repo = new Mock<IOrderRepository>();`
  - `repo.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(order);`
  - Pass `repo.Object` to the class under test.
  - Use `repo.Verify(r => r.SaveAsync(It.IsAny<Order>(), It.IsAny<CancellationToken>()), Times.Once);` only when the call itself is the behavior being tested.
  - Don't mock what you can build: create real values, records and pure classes directly.
- **Time:** use `FakeTimeProvider` (`dotnet add tests/<Name>.Tests package Microsoft.Extensions.TimeProvider.Testing --version 10.*`).
- **Logging:** use `NullLogger<T>.Instance`.
- No network, no real clock, and no file system outside a temp directory in unit tests.
- Never weaken or delete an existing assertion to make a test pass. Fix the code, or ask if the test looks wrong.

## Merge conflicts

Resolve conflicts only when the user asks.

1. `git --no-pager status` and `git --no-pager diff --name-only --diff-filter=U` list the conflicted files.
2. For each file, read the `<<<<<<<`, `=======` and `>>>>>>>` blocks and work out what each side intended. `git --no-pager log -n 5 --oneline -- <file>` on each branch helps.
3. Edit the file so it keeps both intents and contains no conflict markers. If the intents truly contradict each other, ask the user instead of picking one.
4. Build and test. Then `git add <file>` for each resolved file. Staging is allowed here, and only here.
5. Stop. Report which files were resolved and how. Do **not** run `--continue` or commit. The user finishes the merge.

## Boundaries

**OK without asking**
- Read, search, create, and edit files inside this repository.
- Run restore, build, test, format, and read-only git (`git status`, `git diff`, `git log`, `git show`, `git ls-files`).
- `git add <file>` for resolved files while resolving a merge conflict the user asked about (see above).

**Ask first**
- Deleting or renaming files.
- Adding, removing, or upgrading NuGet packages, **except** these pre-approved ones:
  - `Microsoft.Extensions.Logging.Abstractions`, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Options`, `Microsoft.Extensions.Http` in production projects
  - `Moq` and `Microsoft.Extensions.TimeProvider.Testing` in test projects

  Use `--version 10.*` for the `Microsoft.Extensions.*` ones.
- Editing `global.json`, `Directory.Build.props`, `.editorconfig`, or a project's target framework.
- `git stash`, `git reset` (without `--hard`), `git checkout`/`git restore` of files, `git merge --abort`, or `git rebase --abort`.
- Anything outside this repository folder, installing tools, or network access.

**Never**
- Run anything that creates a git commit: `git commit`, `git merge`, `git pull`, `git rebase`, `git cherry-pick`, `git revert`, `git am`, or any `--continue`. The user makes every commit. Leave finished work uncommitted.
- Run irreversible git operations: `git push`, `git reset --hard`, `git clean -f`, `git stash drop`/`clear`, `git branch -D`.
- Edit files outside this repository, inside `.git/`, or in `.clinerules/hooks/`.
- Write secrets, keys, or connection strings into files; use user-secrets or environment variables.
- Put real patient data or other PHI/PII in code, tests, fixtures, logs, or prompts. Use obviously synthetic data only.
- Disable or skip tests, or suppress analyzer warnings, to make a build pass.

**Task & PLAN.md Tracking**
- Check PLAN.md first: At the start of a task, use read_files on PLAN.md in the repository root to understand pending items and current priorities.
- Update upon completion: After completing a task or milestone—and only after dotnet build (and relevant tests) pass—update PLAN.md with editor to mark the item complete (e.g., - [x]) or move it to a completed section, preserving the file's existing format.
- Scope & discoveries: Do not mark partially finished work as done. If you uncover necessary follow-up tasks or blockers during implementation, add them concisely to PLAN.md rather than silently skipping them.

## AI Agent Tips

- **Editor Precision:** When using the `editor` tool, ensure that `old_text` matches the file content EXACTLY, including whitespace and indentation. Even a single missing space or unexpected newline will cause a "text not found" error. If unsure, re-read the file with line numbers to verify.
  - **BOM Awareness:** Some files may contain a Byte Order Mark (BOM). This is part of the file content and must be accounted for if you are replacing from the beginning of the file.
  - **Indentation Accuracy:** The `  12 | ` prefix in `read_files` output is NOT part of the file content. Carefully count and copy the exact whitespace following the `| ` character to ensure an exact match for `old_text`.
- **Incremental Edits:** Perform edits in small, verifiable increments rather than large blocks to avoid exceeding token limits or making unrecoverable mistakes.

