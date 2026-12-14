# Confirm copies the uploaded file out of reach of the Upload slot

An Upload slot's write-only SAS URL has to stay valid long enough for a multi-GB block upload (an hour by default), and a SAS URL can't be revoked once issued. If Confirm validated the blob in place, a User could confirm a small valid clip and then overwrite the same blob with an oversized or non-video file that is never checked again. So Users upload into an `uploads` container, and Confirm makes a service-side copy into a `videos` container, which no Upload slot URL can write. Confirm then measures and probes the copy, not the upload, and deletes the upload. A Rejected Video's copy is deleted too.

Confirm takes longer because of the copy, but a copy within one storage account never moves bytes through the Api. Blobs left behind by Confirms that never finished are in either container, so the cleanup sweep for Videos stuck in AwaitingUpload has to delete from both.

The sweep (`Cleanup:Interval`, hourly; `Cleanup:Cutoff`, 24 hours) deletes the Video rows first, in one statement that only matches rows still AwaitingUpload, and then their blobs. A Confirm that races it either wins and makes the Video Ready, so the sweep no longer selects it, or finds its Video gone when it saves and fails: no Ready Video can lose its file. The cost is that blobs can be left behind: those whose deletion fails after their row is gone (the sweep logs their names, and stops until the next interval so the remaining rows keep theirs), and a copy a losing Confirm finishes writing after the sweep deleted the blobs. Confirm doesn't check the Upload slot's expiry, so that race needs a Confirm arriving after the cutoff, a day after the slot was issued.

## Considered Options

- **A short Upload slot lifetime**: only narrows the window, and a short lifetime breaks slow multi-GB uploads.
- **A user delegation SAS revoked at Confirm**: revoking means rotating the user delegation key, which revokes every outstanding SAS at once, and the local Azurite stack doesn't support it.
- **Checking the blob's ETag before each later read**: every reader of the blob (downloads, the Worker) has to remember to check it, and a failed check leaves a Ready Video whose file can't be used.
