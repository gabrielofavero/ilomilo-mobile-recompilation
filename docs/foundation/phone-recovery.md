# Original phone launch diagnosis

## Observed on 2026-11-21

The connected device is a Lumia 640 XL (RM-1066), running Windows 10 Mobile
15063.1868, ARM. Windows reports its present USB interfaces healthy. Microsoft's
Windows Phone 8.1 SDK and IP-over-USB service are already installed on the PC.
The legacy SDK can connect, and Device Portal is accessible over USB at
`http://127.0.0.1:10080`. This address forwards to the phone; these observations
do not describe the PC's own operating system.

Device Portal lists the installed retail ilomilo and Z0MB1ES packages. The user
reports obtaining both legitimately. Their synthesized package version fields
do not establish the original games' assembly versions. Interop Tools and Root
Tool are installed, but their presence does not establish that root access is
active.

A 35-second Device Portal ETW capture accompanied SDK launch requests for both
games. Each launch produced AppModel-Exec event 3210 and ExecManLogPublisher
event 26 containing `0xC0EA0001`. The installed Microsoft SDK's `winerror.h`
defines this as `ERROR_NO_APPLICABLE_APP_LICENSES_FOUND`, with the text
"No applicable app licenses found." The failure occurs during process creation;
no XNA or Silverlight events were captured. This establishes a licensing block
for these attempts, rather than evidence of a missing game dependency. It does
not establish why the existing licenses are unusable or prove that dependencies
will be sufficient after licensing is resolved.

The phone's SDK clock and HTTP Date header initially reported November 21,
2015. The user corrected the clock to November 21, 2026. A fresh capture still
recorded `0xC0EA0001` for each original game. A normal phone restart, unlock and
third capture reproduced the same two failures. Neither clock correction nor
restarting restored these installations' ability to launch.

## Access limitations

- Device Portal's own UI explicitly excludes launching legacy XAPs. Its launch
  endpoint returned "Package was not found" for these games; this is not evidence
  that the games are absent. The legacy SDK confirms both installed and accepts
  launch requests. Acceptance alone does not establish successful execution.
- Device Portal denies retail app-storage access because it only allows
  developer packages. The legacy SDK also denies listing these games' isolated
  storage. No save backup was obtained.
- Device Portal reports no existing sideloaded-app crash dumps. Its WER endpoint
  is unavailable on this phone. No crash-dump setting was changed.
- The newer WinAppDeployCmd discovers the phone but its app-list command fails
  with `0x80070003`; the Device Portal inventory works. Do not treat that SDK
  failure as a diagnosis of the games.

## Recovery state

Neither original installed game has been replaced or uninstalled. The user
corrected the clock, and the phone was restarted normally. Later, the official
Interop Tools Legacy 2.1.24.0 ARM bundle and its ARM dependencies were deployed
separately to provide a built-in local registry provider. No firmware or
bootloader changes have been made.

The supplied XAPs in this project and the sibling Zombies project match their
existing supported SHA-256 fingerprints. Separate recovery candidates were
prepared locally under ignored `private/phone-recovery/`, with different product
IDs and titles ending in `(Recovery)`. An independent archive comparison checks
that only `WMAppManifest.xml` differs: all 985 other ilomilo entries and 126 other
Zombies entries are unchanged. No assembly, service or in-game entitlement
behavior was patched. A last-resort installation command added **ilomilo
(Recovery)** with product ID `edae3291-33dc-5c25-a4c7-e5c518b6def1`. The command
was interrupted by the user's request to rip the originals before restoration;
the still-running installer process was then stopped. Device Portal confirms the
recovery copy and both original games remain installed. That recovery copy was
initially left untested. After the verified backups below, the Zombies recovery
candidate was also installed through the legacy SDK.
Separate IDs preserve the original installations and use separate save storage.

The user's required order is: rip both original installations and their saved
data, verify those backups, then restore using the supplied project XAPs. That
backup requirement is now satisfied. Ordinary MTP initially exposed only media
folders. After restoring NDTKSvc, enabling Full Filesystem Access and normal
restarts to activate each service change, protected installation and user-data
folders are readable. A private PC-only MTP copier requests read access and
verifies copied file lengths and hashes against independent second reads from
the phone. It checks the final source inventory before issuing a completion
receipt. An installed-file export may preserve encrypted or compiled files;
it must not be described as an exact original Store XAP or a tested reinstallable
package without additional validation.

Verified original exports, kept under ignored `private/phone-recovery/rips/`:

| Game | Installation | App data |
| --- | --- | --- |
| ilomilo | 932 files, 48,602,945 bytes | `Local/profile.imp`, 4,096 bytes |
| Z0MB1ES | 112 files, 77,847,287 bytes | `Local/savegame`, 88 bytes |

Each game's original installation and data are archived together in a ZIP with
source inventories and verification receipts. Every archive entry was checked
against its receipt hash, and the final ZIP SHA-256 values are recorded in the
private backup index. These are installed-file exports, not exact Store XAPs.
Both retail originals remain installed while separate recovery identities are
tested. Each verified original save was transferred through the legacy SDK into
its corresponding recovery copy, then read back and checked against the original
backup's SHA-256. SDK acceptance of a launch request does not establish playable
gameplay.

Separate 35-second recovery launch captures now record XNA content loading,
Update, Draw and DevicePresent activity for each recovery game, with no
`0xC0EA0001` events. The ilomilo capture contains 1,628 DevicePresent events;
the Zombies capture contains 1,846. These counts include start/end events and
are not frame-rate measurements. Each supplied recovery copy reaches its
rendering loop, beyond the original licensing block. On-screen gameplay remains
unverified pending renewed projection permission. Background or suspended process
entries alone do not establish failure or foreground play.

A final Device Portal inventory confirms both retail originals retain Store
origin 3 and both separate recovery identities have developer origin 4. Both
supplied XAP fingerprints remain unchanged.

## Screen viewing and control

Microsoft's Project My Screen application accepted USB projection permission but
displayed a black screen. A private replacement receiver based on the inspected
[WinPhoneProjection protocol](https://github.com/evolution124/WinPhoneProjection)
successfully receives the Lumia's 450 by 800 RGB565 image, with a 960-byte source
row stride and 720 by 1280 physical touch coordinates. Decoding must honor the
transmitted row stride. This observation does not establish the cause of the
Microsoft application's failure.

Direct USB touch packets were inspected from Microsoft's application. The
replacement receiver successfully dismissed a SIM warning and navigated the
Legacy application's onboarding, native provider selection and Interop Unlock
page. A live PC viewer now displays the phone and accepts mouse touch input;
repeated screen-description requests are no longer needed. Screenshots, USB
identifiers, scripts and inspection material remain private.

The Full Filesystem Access switch initially reverted to Off. Restore NDTKSvc
was enabled, restoring its registry service path to the phone's system DLL.
After a normal restart, Full Filesystem Access stayed On. A second normal restart
made protected user profiles readable; actual file transfers then verified the
access. Projection permission must be granted again after a phone restart.

Full package inventories, device identifiers, traces, SDK scripts, candidates and
receipts remain private. Do not commit them. Next: finish on-screen launch checks
of the recovery copies once projection permission is renewed after the final
restart. No playable hardware reference is available yet.

API reference: [Microsoft Device Portal core REST APIs](https://learn.microsoft.com/en-us/windows/uwp/debug-test-perf/device-portal-api-core).
