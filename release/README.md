# Shared packaging code

`windows/package.py` builds Setup and the portable ZIP. It uses `package.py`
here to check the pinned runtime files in `payload.sha256`, stage the package
and compare the finished ZIP with the files on disk. See
[windows/README.md](../windows/README.md) for the build steps.

For a runtime update, review the new files and checksums before you change
`payload.sha256`.
