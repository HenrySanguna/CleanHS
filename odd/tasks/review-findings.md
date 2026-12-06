# review-findings

Objective: fix the high and medium findings of the 2026-12-06 engine review. Branch `fix/review-findings` (from `main` 2157847).
Delivery: one commit per task, `ask-on-risk`. Runner: `dotnet test tests/CleanHS.Core.Tests` (xUnit).

## Specs

- S1 (high) Deletion must never leave the intended folder: no junction race while recursing (e.g. `C:\Windows\Temp`), no redirection through a junction in an intermediate component (e.g. `C:\ProgramData\NVIDIA Corporation\Downloader`). Handle-based deletion; every opened handle's final path must equal the expected path; mismatch = not deleted, reported as redirected (bilingual text). `SafeDelete.Run` signature unchanged.
- S2 (medium-high) A program on a drive that is not present (external / locked / unmapped) must not be reported as orphan (services, tasks, Run entries, Security Center) nor its uninstall entry as broken. Services whose image is under the Windows directory are never orphans.
- S3 (medium) `minAgeHours` emptying: a direct child folder is old only if its whole subtree is older than the cutoff; incomplete measurement = skip.
- S4 (medium) `stopServices`: only services that were running are stopped and restarted.
- Out of scope: low findings 5-7 of the review.

## Tasks

| ID | Specs | Route | Status | Commit |
|----|-------|-------|--------|--------|
| T1 | S1 | inline + independent verifier (risk items 1, 2) | done. RED: 2 of 3 new tests failed on baseline logic (files behind the junction deleted); GREEN 61 tests; verifier verdict S1 met, no blockers | 961b5ed, 992ca79 |
| T2 | S2 | inline | done. RED: 7 new tests failed; GREEN 81 tests | 9d76950 |
| T3 | S3 | inline | done. RED: 2 keep-tests failed; GREEN 84 tests | e82ca83 |
| T4 | S4 | inline | done. RED: 2 tests failed (stopped/started services that were not running); GREEN 88 tests | b99f0e8 |

## Log

- L1 (user, 2026-12-06): "me parece bien empezar por los puntos 1 y 2. pero primero genera un plan para arreglar los fallos altos y medios"
- L3: T1 verifier advisories: (1) names ending in dot/space regressed -> fixed (enumerate with extended path, test added); (2) no fallback when FileDispositionInfoEx unsupported (FAT/exFAT/SMB) -> classic FileDispositionInfo fallback added, UNVERIFIED on such volumes (none available); (3) roots behind subst/mapped drive/user junction are skipped as Redirected -> by design of S1; (4) Texts.cs spacing -> fixed; (5) Missing ignored silently -> same as baseline.
- L4: unverified by anyone: elevated host run, real delete through 8.3 name, subst/mapped drive, exFAT.
- L5: T2 behavior change to note: an uninstall entry whose uninstaller path is relative (not rooted) is no longer reported broken (before: `!File.Exists`); unknown is treated as not broken.
- L6: differential check (read-only `--scan`): baseline 2157847 vs branch head, 27 findings each, same ids, risk and admin flags. RDD is off (decided by global), so no native review was started.
- L7: T3 behavior note: a top-level folder whose tree cannot be read completely is now skipped when `minAgeHours` applies (before: judged by its own mtime). T4 note: if WMI cannot tell whether a service runs, it is treated as not running and left alone.
- L2: plan approved (plan file `~/.claude/plans/me-parece-bien-empezar-expressive-hamming-*.md`). Order: T1, T2, T3, T4.
