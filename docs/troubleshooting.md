# Troubleshooting

## "Device not reachable: macOS is blocking local network access" (Mac)

macOS needs your permission before an app can talk to devices on your network.

1. Press **Allow network access…** in the sidebar status panel, or go to **Settings → Device → Check / ask macOS**.
2. If macOS has never asked, it shows the permission prompt: click **Allow**.
3. If you said no before, macOS won't ask again, so the button opens **System Settings → Privacy & Security → Local Network**. Switch **Pickup Lab** on.

Then press **Sync now**.

## The analyser can't be found

- Check the analyser is switched on and connected to the same Wi-Fi network as your computer.
- On Windows, check that Windows calls the network **Private**: Settings → Network & internet → your connection → Network profile type.
- Check the address matches the IP address shown on the analyser's screen. Routers sometimes hand out a new address; reserving one for the analyser in your router stops that. To change it, click the address in the status panel at the bottom of the sidebar (or use **Settings → Device**), then **Save and Sync**.
- Press **Test connection**. A working connection shows "Connected: N capture files on the device", and which software the Tonefinder has.
- If the analyser is slow to answer, raise **List timeout** and **Download timeout**.

Automatic checks that find the analyser switched off are shown in the sidebar but not logged, so leaving it off doesn't fill the Sync Log.

## Direct Control and Batch Measurement are greyed out

They stay greyed out until your Tonefinder has said that its software is new enough.

- **"Update your Tonefinder to use this page"**: press **How to update…**, then **Update device**. See [Tonefinder software](device-and-sync.md#tonefinder-software).
- **"Connect to your Tonefinder to use this page"**: Pickup Lab hasn't reached the Tonefinder yet. Check that it's on and that its address is right, then press **Sync now**.
- **You've just updated it**: wait until it has restarted, then press **Sync now**.
- **"The upload was cut off"**, or the Tonefinder is back with its old software: nothing was installed. Move it closer to the Wi-Fi and press **Update device** again, or [update it yourself](device-and-sync.md#update-it-yourself).
- **It hasn't come back after an update**: look at its screen. If it's running, its IP address may have changed. If it isn't, switch it off and on. If that doesn't help, write to info@tonewinder.es about recovering it.

## macOS keeps asking for Documents or Local Network access (Mac)

macOS remembers these permissions per app signature. Builds that are only signed for your own Mac ("ad-hoc") get a new signature every time, so macOS asks again after each rebuild. Downloaded releases are signed with a Developer ID and don't have this problem. If you build it yourself, sign with a stable identity (see [Building](building.md#signing-and-notarisation)).

## "Pickup Lab can't be opened because Apple cannot check it for malicious software"

Download the app from the [Releases page](https://github.com/mouldiwarp/pickup-lab/releases), which is signed and notarised. Builds made on another Mac without notarisation are blocked by Gatekeeper. You can still open one by Control-clicking it and choosing **Open**, if you trust where it came from.

## The capture count doesn't match the number of files on the analyser

The sidebar's "N captures" is your **library**. The sync result ("0 new, 24 unchanged") is the **analyser**. They differ when:

- you've deleted files from the analyser: the captures stay in your library (often hidden or archived)
- you've imported files by hand
- the library holds several versions of a re-measured file

## Tone DNA shows "est."

The analyser left its Tone DNA ratings blank for that capture, so Pickup Lab estimated them from the measured frequency response. Estimates are calibrated against your captures that do have device ratings. The radar is drawn dashed. Estimates never replace device ratings.

## A file from the analyser wasn't downloaded

- Open the **Sync Log** to see the error for that file.
- Files with the same name and size as one already in the library are skipped on purpose. If you re-measured a pickup and the file came out the exact same size, use a different file name on the analyser.

## A field can't be edited

Only measured values are locked (shown with a lock): resistance, inductance, capacitance, resonances, Q, peak levels and magnet strength. To change those, measure again. Every construction field and your own details can be edited, including ones the analyser filled in.

## Something went wrong after a change

Every change takes a backup first. Go to **Settings → Maintenance → Restore…** and choose the backup from just before the change.

## Reporting a problem

Open an issue at <https://github.com/mouldiwarp/pickup-lab/issues>. Say whether you're on a Mac or Windows and which version (macOS 15.2, Windows 11 24H2 and so on), the Pickup Lab version (**Pickup Lab → About** on a Mac; on Windows, it's shown at the bottom of the sidebar), the Tonefinder's software (under its address in the sidebar) and what you expected to happen. Don't attach your capture files unless you're happy for them to be public.
