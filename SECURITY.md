# Security policy

## Supported versions

Only the latest release gets fixes. Force Borderless Windowed is a beta; update to the newest version first.

## Reporting a problem

Please don't open a public issue for a security problem. Use GitHub's private reporting instead: on the repository's
Security tab, choose "Report a vulnerability". Say what you found, which version you tested and how to reproduce it.

Things that matter most here:

- The "With administrator rights" option for Start with Windows: it copies the app to `C:\Program Files` and creates a
  scheduled task that runs it elevated. Anything that lets a normal user (or a program running as one) get their own
  code started as administrator through it is a vulnerability.
- File operations done as administrator (settings, log and copy folders), for example through a junction or symbolic
  link.

## Checking a download

Each release has a `SHA256SUMS.txt` and a build provenance attestation from GitHub. The attestation proves that the exe was
built by this repository's release workflow from the tagged commit:

```
gh attestation verify ForceBorderlessWindowed.exe --repo stuoningur/ForceBorderlessWindowed
```

The exe isn't code-signed yet.
