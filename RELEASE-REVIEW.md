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
