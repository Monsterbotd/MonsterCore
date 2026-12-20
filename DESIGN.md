# MonsterCore design system

Adapted from the local Awesome DESIGN.md Supabase reference at `design-md/supabase/DESIGN.md`. Use its restrained surfaces, fine borders, and focused use of green to guide MonsterCore's Windows desktop interface.

## Brand and palette

Keep the MonsterCore name, icon, and existing lime green. Use warm graphite for the interface surfaces.

| Role | Color | Use |
| --- | --- | --- |
| Canvas | `#181715` | Page background |
| Panel | `#22211E` | Cards and grouped information |
| Raised surface | `#302E29` | Secondary buttons and status labels |
| Divider | `#45413A` | Panel edges and separators |
| Input border | `#787267` | Editable controls |
| Text | `#F3F0E8` | Titles, values, and button labels |
| Muted text | `#BDB7AB` | Labels and supporting details |
| MonsterCore green | `#A8E433` | Primary action and brand accent |
| Text on green | `#181715` | Primary button labels |

Use labeled status states with the existing green, amber, and red cues. Keep muted text readable and keyboard focus visible. Use Segoe UI for body text and button labels, with semibold for primary actions and headings. Use Consolas for addresses and ports.

Use warm muted text and icons for unselected sidebar items. Use the brand green for the selected label and icon.

## Dashboard

- Put fleet health, client capacity, and uptime above the totals.
- Keep servers running, active clients, received, and sent in a consistent row. Let the labels and values carry the hierarchy.
- Keep resource and traffic charts below the totals, with labeled values for each series.

## Hosting

- Lead with the listener, its address, access status, and adapter. Place **Check setup** beside the address and show findings directly below.
- Group connected clients, temporary IP blocks, rejected connections, and TLS failures into a single row with clear labels.
- Give public address lookup and connection protection their own panels. Keep **Export diagnostics** and **Security logs** with the protection details.
- Keep panels flat with fine dividers and modest corner radii. Use wrapping for findings and descriptive text so the page remains legible at the app's minimum window width.

## Overview

- Keep the selected server, its status, and its start or stop action at the top.
- Place session controls above the live totals. Group the TCP port, client limit, and idle timeout with labels above their inputs.
- Keep the selected server's counters and charts together.

## Services

- Show the running count and bulk controls above the list. Each row shows the service name, endpoint, clients, status, and its Start, Stop, or Cancel retry action.
- Use a green border for the selected row and a clear keyboard focus outline. Use text labels with the status colors.
- Show Configure, Restart, and Remove with the selected service's details.

## Charts

Use lime for CPU, peach for RAM, mint for received traffic, and amber for sent traffic. Match each value label to its line and use warm gray for axes and grid lines.

## Performance

- Lead with current app CPU, app memory, and the selected server's receive and send rates.
- Keep server selection and chart history range visible. Use the same colors in the readings and the charts below.

## Clients

- Lead with identity, server, and remote endpoint in the connection table. Use Consolas for addresses, ports, and connection IDs.
- Keep the server filter, search, and connection count above the list.
- Put the selected connection and its disconnect action together above the table. Use green for selection and focus, and the error color for disconnect.

## Security

- Place active authenticated and unauthenticated client counts beside TLS failures and access denials. Use warm gray for zero and status colors for nonzero counts.
- Keep the service filter and Security logs together. Put access and expiry notices above the certificate table.
- Show the selected certificate's label, service, and fingerprint next to its name and access controls. Use green to save a name or restore access, and the error color to revoke access.

## Test Client

- Group connection settings and certificate controls in a graphite panel. Use green for Connect and the error color for Disconnect.
- Keep connection status and byte totals above the session log. Use Consolas for addresses, ports, fingerprints, and log entries.

## Logs

- Keep **Export visible**, **Copy**, and **Open folder** above the log. Keep **Clear visible** apart from export.
- Place server and severity filters next to search. Keep timestamps, severity labels, and messages aligned. Use amber for warnings and red for errors and critical events.
- Show the first line of each event in the list. Keep stack traces and other multiline details expandable, and include the full message in copy and export.

## MonsterCore icon

- Center the larger mascot over the MonsterCore wordmark. Use the same image bounds for the resting pose, animations, and failure state.
- Blink every 10 seconds while the window is active and the mascot is idle. Navigation, listener changes, and a click on the icon can interrupt a blink.
- Show the X-eye image for a failed service. Keep text status available independently.
- Let the user play the combined animation by clicking the icon. Honor the Windows animation preference.

## Settings and service dialogs

Use the same graphite surfaces, muted labels, and lime primary actions as the main pages. Use green for the current tab and keyboard focus in fields. Keep save and navigation actions visible while longer forms scroll.
