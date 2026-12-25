# 0095 — The engine runs on .NET 11 and the screens on Node 26

- **Status**: accepted
- **Date**: 2026-12-24
- **Applies to**: both editions, and only what they are built with and run on. Adds no column and no
  migration, collects nothing new, and changes no verdict and no ruleset. Nothing in `integrations/`
  or the tracker changes except the Node image the WordPress plugin's smoke test starts.
- **Revises**: [0050](0050-the-package-manager-follows-its-stable-channel.md), whose reason for
  holding pnpm 12 was how each image obtained its package manager; and
  [0053](0053-a-time-zone-is-called-by-the-name-it-goes-by-now.md), whose names were checked on the
  image the engine ran in then.

## Context

The engine ran on .NET 10 and the dashboard on Node 24, each the long-term support release when it
was chosen. Both have a successor that is supported today, and staying put buys nothing:

- **.NET 11** is a standard-term release, which is two years of fixes.
  [Its support ends on 14 November 2028](https://dotnet.microsoft.com/platform/support/policy/dotnet-core),
  the same day .NET 10's does.
- **Node 26** became the long-term support release on 28 October 2026, eight days after Node 24 went
  into maintenance. [It is supported until 30 April 2029](https://github.com/nodejs/Release), a year
  longer than 24.

Four things come with the two numbers, and each needed an answer of its own:

- **The operating system moves.** Microsoft publishes its Ubuntu images of .NET 11 for Ubuntu 26.04
  and not for 24.04, which the engine's image was built on.
- **Node no longer brings corepack.** It stopped with version 25, and corepack is how every image
  here obtained pnpm.
- **The runtime carries nine more libraries.** They are part of .NET 11 itself, the
  `Microsoft.Extensions` abstractions for hosting, configuration and logging and the options library
  among them. A project that also names one of them as a package is warned, and a warning is an
  error here.
- **A save the database gave up on arrives differently.** When PostgreSQL abandons a write — the
  loser of a deadlock, a serialisation failure, a connection that dropped — version 10 of the Entity
  Framework provider raised an `InvalidOperationException` advising a strategy that retries. Version
  11 raises `DbUpdateException`, which is also what a refused write has always raised. Three places
  in the product read every `DbUpdateException` as "somebody else saved this first": the bookmark
  the judging starts for a website, and in the commercial edition the start of an account's
  subscription and the record of a payment event already acted on. On version 11 each would have
  taken a failure for an answer. The last of them would have told the payment processor that an
  event had been dealt with when none of it had been saved, and the processor would never have sent
  it again.

## Decision

**A runtime moves by its major, by hand, with everything that names it.** For .NET that is the SDK
in `global.json`, the target framework in `Directory.Build.props`, the packages that follow the
runtime's major in `Directory.Packages.props`, and the `sdk` and `aspnet` images in each Dockerfile.
For Node it is the image in each Dockerfile, the version each workflow sets up, `engines.node`, the
type definitions in the catalogue, and the image the WordPress plugin's smoke test starts. No updater
proposes either (0043), so `.github/dependabot.yml` holds back a new major of every package that
follows the runtime.

**The engine's image is Ubuntu 26.04, checked for what the product asks of it.** On
`dotnet/aspnet:11.0-resolute`:

- all nineteen pairs of names 0053 reads as one place are known, both names of each, and each pair
  keeps the same time;
- money, numbers, short dates and international hostnames are written as they were on 24.04. The
  long form of a date gained a comma in the English of Britain and of India, and nothing in the
  product writes that form;
- `openssl`, which the commercial edition's admin application makes its certificate with, is there,
  and a certificate made in the earlier image opens in this one.

**A library the runtime carries is not named as a package.** Its four entries leave the version
table, and the projects that named them use the copy the runtime brings. `Http`, the health checks,
the hybrid cache and the rate limiter stay as packages: the class libraries that use them target the
runtime alone, which does not hold those.

**Each image installs its package manager with npm, which Node still brings.** What `packageManager`
in `package.json` holds — `pnpm@11.29.1` — is a package and a version as npm writes them, so an image
asks npm for exactly that and the version stays written once. Two other ways were set aside.
Installing corepack from npm first adds a program whose only work here would be to install another
one, and one Node itself has stopped shipping. Naming the version in each Dockerfile makes three more
places to keep in step. What is given up is corepack's own check of the registry's signature: npm
checks the archive against the digest the registry gives for it, which finds a damaged download and
not a registry that has been taken over.

**pnpm 12 is held for a plainer reason than before.** npm runs a package's install scripts, which is
how version 12 puts its program in place, so 0050's reason is gone. It stays out of this change
because a new major of the package manager is proved on its own.

**A save that failed is told from one already done by what the database said.** Each of the three
places now asks for PostgreSQL's own code for a key already taken, and the record of payment events
asks for the name of its key as well, because the same save can meet other unique keys and only that
one means the event was acted on. The judging's bookmark also accepts the code for a website removed
in between, which is the other way that write is refused. Any other failure stays a failure: the
judging asks again on its next run, the request fails, and the payment processor sends the event
again. Each is held by a test in which PostgreSQL itself gives up on the write, with the code a
deadlock has.

## Consequences

**Going back is running the earlier release.** Neither store's schema moves, and what keeps somebody
signed in reads the same on both. On one database, a sign-in made under .NET 10 held once the engine
had been replaced with this one, a sign-in made under this one held after going back, and a page
opened before either swap could still save. The questions the dashboard asks were answered alike by
both, the clock aside.

**The engine describes its API as OpenAPI 3.2.** `/openapi/v1.json` is written by ASP.NET Core, which
wrote 3.1 in version 10, and it now also states the refusal a signed-out caller receives. No part of
the product reads that document.

**The engine needs a processor of level x86-64-v2 or newer.** .NET 11
[does not start on an older one](https://learn.microsoft.com/dotnet/core/compatibility/jit/11/minimum-hardware-requirements).
ClickHouse 26.3, which every compose profile runs, is compiled for that same level, so a machine that
runs the stack today still does. Arm64 is unchanged.

**A contributor working outside the containers needs the .NET 11 SDK and Node 26.** Nobody running
the product does: `docker compose build --pull`, which is how an installation is updated, fetches
both.

**The next move is dated.** .NET 11 receives its last fix on 14 November 2028, so the engine is on
its successor before then.
