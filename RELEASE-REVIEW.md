# MonsterCore 1.3.0 release review

## Changes reviewed

- Profile writes and deletions check for changes by another instance.
- Listener recovery preserves the session's TLS and address rules while saved changes remain pending.
- Message contents respect the Information threshold. Live display and inclusion in files and reports require separate choices.
- The extended test now exercises authentication, revocation, reconnects and message privacy. Missing live TCP coverage makes the run incomplete.

## December 16, 2026 stability run

The 30-minute Windows development run completed 6,165 cycles, 24,672 simulated sessions and 100 listener restarts. Four live loopback clients transferred 6,312,960 bytes in total. Both simulated and live session counts returned to zero.

All 60 in-memory TLS rounds passed. These exercised authentication, revocation, reconnects and message logging privacy separately from the live TCP traffic.

| Runner measurement | First sample | Peak | Final |
| --- | ---: | ---: | ---: |
| Managed heap (MiB) | 1.21 | 1.46 | 1.08 |
| Working set (MiB) | 65.8 | 80.3 | 77.5 |
| Handles | 542 | 571 | 566 |

These samples cover the test runner for half an hour. They cannot establish long-term desktop memory use.

## Release checks

The first packaged run passed 88 checks before finishing with two Windows loopback skips. Run the packaged checks with local TCP available before distribution. Require a successful exit and no skipped checks. Verify the ZIP checksum and each extracted file against SHA256SUMS.txt before upload.
