# 0086 — The WordPress plugin is installed from WordPress.org

- **Status**: accepted
- **Date**: 2026-12-12
- **Applies to**: both editions. The dashboard's **Tracking code** panel stops handing the plugin
  out and links to its page in WordPress's plugin directory; neither dashboard image packages it
  any more, and a hosted release no longer checks a download after it is deployed. The plugin, its
  checks and its publication to the directory are unchanged, save where the archive is written.
  Nothing collected, stored or kept changes.
- **Revises**: [0072](0072-a-wordpress-website-is-measured-by-a-plugin-it-installs.md), whose
  decision "The dashboard hands the plugin out" is replaced by this one. The plugin it describes,
  and the rest of that record, stand.
- **Revised by**: [0090](0090-the-dashboard-hands-the-plugin-out-while-wordpress-org-does-not.md).
  While WordPress's plugin directory does not offer the plugin, the dashboard hands it out again,
  as ADR 0072 decided, and this decision is suspended.

## Context

When the plugin was first written it was not yet in WordPress's plugin directory, and the
dashboard handed it out so that somebody could install it before the directory had accepted it.
The directory has published it since 1.0.1, and every copy, however it was installed, is offered
the directory's versions as ordinary updates, because the plugin carries no `Update URI`.

A second way in now costs more than it gives. A file the dashboard hands out is a file somebody
keeps: it is installed weeks later, from a download folder, at whatever version it was. The
button named a version that had to be kept in step with the plugin by hand, and every dashboard
image carried the plugin and the script that packages it only to serve one file. And the panel
told a reader two ways to do one thing, when one of them — searching for the plugin inside
WordPress — is the way WordPress itself offers.

## Decision

**The panel links to the directory instead of handing over a file.** The first WordPress step
names the directory install as WordPress prints it — **Plugins**, **Add Plugin**, a search for
**Dewiride Analytics**, **Install Now**, **Activate** — and beneath it a link, **See it on
WordPress.org**, to `https://wordpress.org/plugins/dewiride-analytics/`. It opens in a new tab,
says so to a screen reader, and carries `rel="noopener noreferrer"`. The version is not stated on
the panel: the directory states it, beside what the plugin needs, and a second statement is one
that can disagree.

**The dashboard serves no download.** `frontend/apps/web/src/lib/downloads.ts`, the
`/downloads/:path*` caching rule in `next.config.ts`, and the address's cases in `proxy.test.ts`
and `routes.test.ts` are gone. `pnpm dev` and `pnpm build` no longer package the plugin first, and
neither `frontend/Dockerfile` nor `ee/deploy/dashboard.Dockerfile` copies the plugin or the
script. A hosted release's last step proves six addresses instead of seven.

**The archive is still made, for its checks and its publication.**
`scripts/package-wordpress-plugin.mjs` writes
`integrations/wordpress-plugin/dist/dewiride-analytics.zip`, ignored by Git, and compares the
three places that state the version — the plugin's `Version:` header, its
`DEWIRIDE_ANALYTICS_VERSION` constant and the readme's `Stable tag:` — as it compared four. The
shared action and the publication read the archive from there, so what Plugin Check passes and
what the directory receives are still one file. `pnpm build:wordpress-plugin` packages it by hand.

## Consequences

- Somebody setting up WordPress is shown one way to install the plugin, the one WordPress offers.
- A WordPress that takes plugins only by upload can still take this one: the directory's page
  offers the file, and the readme's installation notes say how to upload a zip.
- A dashboard image no longer changes when only the plugin does.
- `tracking-code.test.tsx`: "links to the plugin in the directory WordPress installs it from, in a
  new tab" replaces "also hands over the plugin itself, and says which version it is"; "names each
  thing to press the way WordPress does" no longer expects **Upload Plugin**.
