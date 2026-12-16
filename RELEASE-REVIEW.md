# MonsterCore 1.1.0 stability review

Reviewed the development build on December 15, 2026, before final packaging. The review covered TCP start, restart and shutdown, profile persistence, bulk actions, dashboard counters, client selection, logging and Windows packaging.

## Findings and fixes

| Impact | Finding | Change |
| --- | --- | --- |
| High | Restart disconnected existing clients before trying an occupied replacement port. A live regression test reproduced the outage. | When the port changes, MonsterCore starts the new listener before draining the old one. A bind failure leaves the original connection usable. |
| High | Settings export could overwrite an additional server profile without updating the running app. | Export rejects the primary settings path and the managed Services folder. |
| Medium | Saving a description with a temporary limit active could mark saved defaults as pending and replace that limit at restart. | Profile saves compare the old and new saved network fields before queuing changes. |
| Medium | Start All could report an input error in its dialog while Dashboard showed no failed starts. | Failures while reading temporary settings now update the profile's error state. |

## Verification

- Debug and Release built with zero warnings and zero errors. All 80 checks passed in each configuration and in the packaged Windows x64 runner.
- The two-server check restarted one listener 100 times. The other client retained its identity and transferred 25,600 bytes. Across both servers, the runner verified 101 greetings, zero rejections, exact traffic totals and no remaining clients after Stop All.
- A separate three-minute Release run exercised four loopback clients and 2,524 simulated sessions. It transferred 643,072 live TCP bytes over 628 cycles and completed 100 listener restarts. Both session counts reached zero.
- The ZIP and six manifest entries passed SHA-256 checks. The extracted WPF app auto-started two temporary local profiles. Both clients read the 1.1.0 greeting and sent 74 bytes each. Closing the window drained both clients and the process exited successfully.

| Runner sample | Managed heap after full GC | Working set | Handles |
| --- | ---: | ---: | ---: |
| First active sample | 0.63 MiB | 48.8 MiB | 332 |
| 30 to 150 seconds | 0.61 MiB | 43.5–47.2 MiB | 307–331 |
| After drain and restart loop | 0.44 MiB | 47.1 MiB | 345 |

## Handle follow-up

An isolated process repeated ten batches of 100 loopback starts and stops without clients. After a half-second pause, counts ranged from 358 to 367. After forced collection and finalization in the probe they ranged from 260 to 267, including 262 in batches three through nine. The immediate increase did not accumulate by 100 handles per batch. No forced collection was added to the app.

## 30-minute extended test

The December 15 report `MonsterCore-Stability-20261215-213133.txt` identifies MonsterCore 1.1.0. The run passed with 6,285 cycles, 25,152 simulated sessions, 6,435,840 live TCP bytes and 100 listener restarts. All 60 active samples recorded 12 simulated sessions and four live TCP clients. Both counts reached zero at shutdown.

Managed memory ranged from 0.58 to 0.60 MiB while active and ended at 0.41 MiB. The working set ranged from 77.0 to 82.5 MiB and ended at 81.2 MiB. Handles ranged from 330 to 366 and ended at 361. Average handles fell from 345.2 in the first five minutes to 336.4 in the last five. The run showed no sustained managed heap or handle growth.

## Remaining limitations

The report identifies the version but does not include the executable hash or commit. The runner measures its own resources. Long-running WPF memory use and high client counts remain unverified.

Same-port restarts still release the old socket before rebinding. If another process claims it in that interval, the listener can stay offline. The development package remains unsigned and lacks authentication and TLS.

---

# MonsterCore 1.0.0 local release review

Scope includes the WPF host and client, settings and migration, logging, shared statistics, TCP lifecycle, diagnostic runner and packaging. This review covers local operation. It does not certify the app for public hosting.

## Findings addressed

- The 0.0.8 report had 23 impossible managed values in 60 samples. The runner now subtracts fragmented bytes from the heap size in one completed full GC snapshot. Invalid snapshots fail the test. The dashboard still measures the app working set separately.
- The WPF exit handler could return before host shutdown completed. Exit now waits for the host and log writer. A failing disconnect subscriber is logged, and listener state is reset even if drain fails.
- Failure to remove a locked expired log could discard current entries. Cleanup now reports its own warning and allows the writer to continue.
- Packaging previously accepted skipped live checks. An incomplete quick suite now blocks packaging. Setup reports failed builds and resolves the solution relative to the script.

## Evidence

The packaged runner passed 28 checks, including 64 retained-buffer measurements and 60 samples during live traffic with ten connected clients. A separate two-minute run of the revised sampler maintained four loopback clients and twelve simulated sessions, completed 1,708 simulated sessions, transferred 434,176 live bytes and restarted the listener 100 times. Active managed samples ranged from 0.61 to 0.63 MiB. The final sample after drain was 0.43 MiB.

The immediate post-restart handle count was 402. A separate 1,000-restart probe in ten batches observed 297 to 298 handles after collection and finalization in batches three through ten. Immediate post-restart readings include resources still awaiting cleanup.

A fresh extraction passed archive and file hash checks. With an expired log locked, the packaged desktop host accepted a loopback client, read four bytes and logged the disconnect before server stop and host shutdown.

## Remaining limits

- The 30-minute v0.0.9 test completed with 24,876 simulated sessions, 6,365,184 live TCP bytes, 100 restarts and zero remaining connections. All 60 managed samples were valid (0.57 to 0.60 MiB). This was a test of the runner and TCP library. It cannot exclude slower growth in longer sessions.
- The client ceiling of 10,000 is a configuration bound. Capacity at that concurrency was not measured.
- The default listener accepts all local IPv4 interfaces. For testing on one PC choose This PC only. The build remains unsigned and lacks authentication and TLS.
