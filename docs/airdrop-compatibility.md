# Native AirDrop (C# MacDock): compatibility and gate record

Last updated 2026-11-30. **Native AirDrop does not work yet.** No Apple device has been tested.

## Development PC (read-only inventory)

| Part | Value |
|---|---|
| Machine / OS | model 82B5, Windows 11 Home build 26300, Secure Boot on |
| Wi-Fi | Intel AX200 160MHz, `PCI\VEN_8086&DEV_2723&SUBSYS_00848086&REV_1A`, driver 22.80.0.9 (2021-08-19), no hosted network |
| Bluetooth | Intel Wireless Bluetooth, `USB\VID_8087&PID_0029` |
| Ethernet | Realtek PCIe GbE, disconnected |
| USB Wi-Fi | none plugged in |
| Tools | cargo/rustc, cmake, git, dotnet present |

## Upstream (licence and head commit as read from GitHub; READMEs inspected, nothing built or vendored)

| Project | Commit | Licence | Relevance here |
|---|---|---|---|
| t4t5/owly | c237b2e | MIT | Protocol core. Radio is Linux only; lists AX200 as exclusive mode on Linux |
| JungyoKim/WirDrop | f226a1b | MIT (radio crate has BSD-3-Clause rtw code, Realtek firmware licence) | Windows, WinUSB, no kernel driver, Secure Boot on. USB `2357:012E` (TP-Link Archer T3U Nano) or `0BDA:8912` (ipTIME BE6500UA) |
| gsl0001/windows-airdrop (PulseIt) | 2b33695 | GPL-3.0-or-later by default, with GPL-2.0/MIT parts | Windows, USB `2357:012D` (TP-Link Archer T3U), developer preview, 1 GiB limit |
| zheznanohana/nekodrop | 812330f (v2.4.2) | GPL-2.0, parts GPL-3.0 | Built-in Intel including AX200; see below. Driver replacement was declined by the owner 2026-11-29 |
| 21Suspect/AirDrop-for-Windows | 9ae8771 | GPL-3.0 | AX211 only; Test Mode and Secure Boot off. Not usable |
| raph559/winawdl | 0db7031 | MIT with GPL parts | Realtek RTL8852CE only |
| seemoo-lab/owl | 0ee3263 | GPL-3.0 | Original AWDL; Linux/macOS |
| seemoo-lab/opendrop | 11fe7ba | GPL-3.0 | Protocol reference |
| thelok1s/mosey-extended | 7656696 | GPL-2.0 | Android only |
| WireGuard/wintun (mirror) | ec0a6b9 | see repo | Used by WirDrop for the awdl0 interface |

## Built-in AX200: nekodrop (verified from source and issues 2026-11-30)

Earlier research looked at a stale fork (`lincoo2019/nekodrop`, v0.1.2). The upstream is `zheznanohana/nekodrop`, GPL-2.0. Pin: stable **v2.4.2**, commit `812330f055767addd0015598bd289807e29a8210`; setup 122,259,289 bytes, SHA-256 `ba07ccb59c66160ab657388e0d6acee8a9b3dc47037cc88804f483a8ee9bad15`, unsigned. (v2.4.8 is a preview.)

| Report (upstream users, not this laptop) | Setup | Result |
|---|---|---|
| issue #1 | AX200 same subsystem, AMD, build 26300, HVCI on, v0.1.1 | iPhone to PC received. Sending not tested |
| issue #4 | AX200, VBS on, HVCI off, v0.1.7 to 0.1.18 | Both directions; send about 1.3 MB/s, receive about 4.8 to 9 MiB/s, discovery 1.5 s to about 100 s; one aggregation fault |
| source comment citing #4 | AX200 | 9 to 25 MiB/s after aggregation became default |
| issue #60 | AX200 same subsystem, Home SL 26300.9974, 2.2.5 | Lost Wi-Fi in concurrent mode; reporter confirmed working after 2.2.6 |
| issue #33 | AX200, concurrent | Windows shows no WLAN interface (internet goes through a TAP adapter); on-demand mode avoids it |

How it works (installer, INF, DESIGN.md): the AX200 is rebound from Intel's driver to a UMDF user-mode register proxy (`winawdl_regproxy`, WUDFRd, no own kernel driver). The package is signed on this PC with a new certificate added to LocalMachine Root and TrustedPublisher (private key deleted afterwards). Also installs: LocalSystem auto-start service, TAP-Windows6 adapter, Wintun, firewall rules (AirDrop on fe80::/64; Android Share, LocalSend and others on the local subnet), an Explorer menu package. Update check on by default. Default mode is **concurrent**, so it takes the card as soon as the service starts. The radio uses user-mode DMA: upstream states an administrator process driving it could make the card write any physical memory. Firmware `iwlwifi-cc-a0-68.ucode` under Intel's redistribution licence. Parts are GPL-3.0 (awdld/OWL); MacDock links and ships none of it.

This laptop: Lenovo 82B5, build 26300.9974, AX200 `SUBSYS_00848086 REV_1A`, driver 22.80.0.9 (`oem81.inf`), Secure Boot on, VBS and **Memory integrity running**, vulnerable driver blocklist on, Bluetooth OK, Wi-Fi on 5 GHz channel 36.

Decision: AX200 through an installed nekodrop, on-demand mode. **Not installed; waiting for the owner's approval.** Recovery kit: `airdrop-recovery/` (driver copy hash-matched, script dry-run only). USB adapters via WirDrop stay an optional fallback.

MacDock side: when nekodrop is installed, the Control Center AirDrop panel drives it (`mac-dock/NekoDrop.cs`): receive toggle with 10-minute expiry, nearby devices, send files (not folders), Accept/Decline dialog, percent, cancel, completion toast, Downloads\AirDrop. Written from upstream source; tested only with hand-written events and mock panel rows. Not done: Explorer menu, Island request card, speed readout, folders, destination setting.

## Gates

| Gate | State |
|---|---|
| G0 Inventory | Done |
| G1 Protocol build | Partial: IPC framing and coordinator have self-tests (`MacDock.exe --airdrop-selftest`). No helper built, no radio backend enumerated |
| G2 Real interoperability | Blocked: needs approval to rebind the AX200 |
| G3–G6 | Not started. Panel controls written; on this PC it shows Not set up |

Next hardware test (after approval): install v2.4.2 with on-demand mode, confirm Wi-Fi returns after idle, then iPhone to PC and PC to iPhone with SHA-256 comparison.

## Helper IPC (version 1)

Frame: 4-byte little-endian length (max 64 KiB) then UTF-8 JSON `{"v":1,"id":"…","type":"…","body":{…}}`. Requests and events are the names in the brief, section 5; unknown types and versions are rejected (`mac-dock/AirDropPipe.cs`).

Required when the helper is added: pipe ACL limited to the signed-in user and session, client checks the server process id against the helper it launched by absolute path, helper enforces the 10-minute expiry itself.
