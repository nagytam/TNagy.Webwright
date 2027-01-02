# Security policy

## Supported versions

Only the most recent package published from `main` receives security fixes. Packages are versioned
`0.0.0.<run number>` until the project starts using release tags, so update to the newest package to get a fix.

## Reporting a vulnerability

Please do not open a public issue for a security problem.

Report it privately through GitHub's private vulnerability reporting: on the repository, open the **Security** tab
and choose **Report a vulnerability**. Include:

- the version or commit you tested, and your .NET and operating system versions;
- the browser and its version, if the problem depends on it;
- the steps or code that reproduce the problem, and what you expected to happen;
- the impact as you understand it.

The maintainer reads reports there and replies as soon as practical. If a report is accepted, the fix is prepared in a
private advisory, released, and then described in the advisory.

## What is in scope

The library starts and controls a browser, and it writes files that can hold sensitive data. Reports about these are
welcome:

- a way to make the library run or send data somewhere the caller did not ask for;
- a leak through the files the library writes. [Sensitive output](docs/sensitive-output.md) lists what traces, HAR files,
  storage state, recordings and videos contain. A leak that the documentation does not mention is a valid report;
- problems with the handling of credentials, cookies or downloads;
- weaknesses in the local CDP connection, the bundled test servers or the Chrome downloader (for example a download
  that is not verified as intended).

Problems in Chrome itself belong to the Chromium project. Report them there. A bug that only exists in your own test
code is not a library vulnerability.

## Handling sensitive output

Traces, HAR files, storage state files and recordings can contain cookies, tokens and form contents. Do not attach them
to a public issue. Remove or redact them first, or describe the problem without them.
