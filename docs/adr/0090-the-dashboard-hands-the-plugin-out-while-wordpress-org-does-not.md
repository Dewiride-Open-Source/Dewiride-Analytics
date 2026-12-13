# 0090 — The dashboard hands the plugin out while WordPress.org does not

- **Status**: accepted
- **Date**: 2026-12-13
- **Applies to**: both editions. The dashboard's **Tracking code** panel hands the WordPress plugin
  out again and names the upload as the way to install it; both dashboard images package it before
  they build, and a hosted release checks after it is deployed that the download answers. In `ee/`,
  the public website's WordPress page stops linking to the directory's page and names the dashboard's
  download in its steps. The plugin, its checks and its publication to the directory are unchanged.
  Nothing collected, stored or kept changes.
- **Revises**: [0086](0086-the-wordpress-plugin-is-installed-from-wordpress-org.md), whose decision
  stands suspended until WordPress's plugin directory offers the plugin again.

## Context

ADR 0086 stopped the dashboard handing the plugin out because WordPress's plugin directory offered
it. On 2026-12-12 the directory closed the plugin pending a full review of it. While it is closed,
its page there offers no download, and a search for it inside WordPress finds nothing — the
directory's search answered no results for "dewiride analytics" on 2026-12-13. The first WordPress
step on the panel named exactly that search, so somebody setting up WordPress had no way to install
the plugin at all.

## Decision

**The panel hands the plugin over again, and the upload is the way in.** The first WordPress step
offers the download, labelled with its version, and names WordPress's upload as WordPress prints it:
**Plugins**, **Add Plugin**, **Upload Plugin**, the file, **Install Now**, **Activate Plugin**. It
names no search and links to no directory page.

**Everything ADR 0086 took out of the build is back as ADR 0072 had it.**
`frontend/apps/web/src/lib/downloads.ts` states the version the button names, and packaging the
plugin fails when it disagrees with the plugin's header, its constant or its readme's `Stable tag:`.
`next.config.ts` caches `/downloads/:path*`, `proxy.test.ts` and `routes.test.ts` pin that the
download is neither forwarded nor redirected, `pnpm dev` and `pnpm build` package the plugin first,
both dashboard images copy the plugin and the packaging script, and the archive is written to
`frontend/apps/web/public/downloads/`, where the shared action and the publication read it. A hosted
release's last step proves seven addresses again.

**The public website says the same.** Its WordPress page names the dashboard's download in the
install step, and its sentences say the plugin is installed and its values pasted rather than that it
is installed from inside WordPress. The link to the directory's page is gone from its first screen,
because that page says the plugin is closed.

**ADR 0086 applies again once the directory offers the plugin**, by taking this change back out.
A copy installed from the download in the meantime needs nothing: the plugin carries no
`Update URI`, so the directory's versions reach it as ordinary updates, as they reach a copy
installed from the directory.

## Consequences

- Somebody setting up WordPress can install the plugin, by upload, while the directory cannot offer
  it.
- What ADR 0086 gave up returns with the download: a file somebody keeps and installs later at
  whatever version it was, a version on the button kept in step by the packaging check, and a
  dashboard image that changes when only the plugin does.
- `tracking-code.test.tsx`: "hands over the plugin itself, and says which version it is" replaces
  "links to the plugin in the directory WordPress installs it from, in a new tab"; "names each thing
  to press the way WordPress does" expects **Upload Plugin** and **Activate Plugin** in place of the
  search.
