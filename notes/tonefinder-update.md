# How the Tonefinder installs new software

What **Update device** relies on. Found on 2026-12-29 by reading the program code of versions 42, 3.0.1 and 3.0.2; the page
and the way an upload is handled are the same in all three. Read this before changing `FirmwareUpdate.swift` / `.cs`, and
check the code of any other version before adding it to `updatesFrom`: the software already on the Tonefinder receives
the upload, not the new one.

## The request

`/serverIndex` has a form that sends one `POST /update`, `multipart/form-data`, with one file in a field called `file`. The
page's sign-in happens only in the browser. Nothing else is sent, and no separate restart is needed.

## What the Tonefinder does

1. It refuses if it's busy ("Device busy") or has no slot for an update.
2. It writes to the slot it isn't running from. The first 16 bytes are kept back until everything has arrived, so half a file
   can never start.
3. It checks that something arrived, that as much was written as was sent, and the image's own checksum.
4. Only then does it select the new slot, answer `200` with "OK: image verified and selected. Rebooting.", and restart by
   itself about 0.3 seconds later.
5. If anything fails it answers `500` with the reason, and keeps running what it had.

So a cut-off or damaged upload is harmless. The remaining risk is a complete, valid image that doesn't work on the device.
That's why Pickup Lab only ever sends the one file whose checksum is built in, and why that file has to be tried on a real
Tonefinder before a release (`scripts/check-firmware.sh --release`).

`GET /firmware_status` only reports: version, memory, and the slots running and selected (`running`, `boot`).

## Pages it doesn't have

A Tonefinder doesn't answer 404 for a page it doesn't have: it accepts the request, then closes the connection without sending
anything. TF_42 does this for `/pickupLab/control`. So silence there doesn't mean the Tonefinder is off. Pickup Lab then asks
`/firmware_status`, which all three versions have. (Seen on a real Tonefinder with TF_42 and 3.0.2, 2026-12-29.)

## What Pickup Lab does

Checks the version, slots and that it's free → downloads (or reuses a copy) and checks size and SHA-256 → sends it once →
leaves it alone for 10 seconds → asks for the version every 3 seconds for up to 5 minutes. Done means the Tonefinder itself
reports 3.0.2 or later. A lost answer is never followed by a second upload. Syncing, measuring and quitting wait meanwhile.

The touchscreen (TFT) has its own file. Its version doesn't have to match for 3.0.2 (confirmed by Felix).
