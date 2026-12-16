import type { ComponentType } from 'react';
import type { AnalyticsWindow } from '@/lib/analytics/period';
import type { Site } from '@/lib/api/schemas';

/**
 * The seam the two editions of the dashboard meet on.
 *
 * It mirrors the one the engine has. Which edition a build is comes from which module the bundler
 * resolved `@edition` to, decided once at build time — never from a flag read while the product is
 * running, and never from a branch in a component. Neither edition's screens are in the other's
 * bundle, which is the whole point: one of them is not free software.
 *
 * A screen an edition does not offer is `null` rather than absent, so the route that would show it
 * can be written once, publicly, and send somebody somewhere sensible instead.
 */
export interface EditionModule {
  /** Which edition this is. Nothing branches on it; a test reads it to prove the seam resolved. */
  readonly name: EditionName;

  /**
   * The screen somebody uses to create an account of their own.
   *
   * Nothing in the open-source edition: an installation is claimed once by whoever set it up, and
   * everybody else is added by them. Self-service sign-up only means anything where somebody else
   * is running the service.
   */
  readonly signUp: ComponentType | null;

  /**
   * The screen showing what an account is entitled to and how much of it has been used.
   *
   * Nothing in the open-source edition. A self-hosted installation measures whatever its owner
   * points at it, so there is no allowance to show and nothing that could run out.
   */
  readonly plan: ComponentType | null;

  /**
   * A strip above every screen, for the one thing an account needs to be told before it reads
   * anything else.
   *
   * Rendered when the edition has something to say and absent otherwise, which is almost always.
   * It decides for itself: a component that appears on every screen must be able to return to
   * nothing without the screens knowing about it.
   */
  readonly notice: ComponentType | null;

  /**
   * What this edition has to say about money when an account is closed, or about to be.
   *
   * Shown on the card that closes an account and on the screen that says it is closed. Nothing
   * in the open-source edition: on a server somebody runs themselves there is no arrangement to
   * stop and nothing being paid for, so there is nothing to say.
   */
  readonly closure: ComponentType | null;

  /**
   * Screens this edition adds inside the account.
   *
   * Appended after the product's own, so the ones the whole product has stay first and in the
   * order they are written. Inside the account rather than in the bar across the top: what an
   * edition adds here is something somebody settles once and comes back to occasionally, and the
   * bar has room for the screens people open every day.
   */
  readonly settingsSections: readonly EditionSection[];

  /**
   * Cards this edition adds to a website's overview, directly under where its visitors came from.
   *
   * Each is handed the website and the period every other card counts over, and is started afresh
   * whenever either changes, so it never shows one period's figures beneath another's picture.
   * None in the open-source edition, which reads no campaigns for a card to count.
   */
  readonly overviewPanels: readonly ComponentType<OverviewPanelProps>[];

  /**
   * Cards this edition adds to the screen holding what belongs to the person signed in, under the
   * product's own.
   *
   * For a choice that is one person's rather than the account's — which messages they are sent.
   * None in the open-source edition, which sends nobody anything on a schedule.
   */
  readonly personalCards: readonly ComponentType[];

  /**
   * The screen a link for stopping a scheduled message lands on.
   *
   * Reached from a message, signed in or not, so it is handed nothing and reads what it needs from
   * its own address. Nothing in the open-source edition, which sends nothing on a schedule: the
   * address puts somebody on the sign-in screen instead.
   */
  readonly emailStop: ComponentType | null;

  /**
   * Wording for this edition's own screens, by language.
   *
   * Kept apart from the product's catalogue rather than mixed into it, so that the open-source
   * repository does not carry the copy for screens it does not have — and so that adding a language
   * to the commercial edition stays a translation job in the repository that owns those screens.
   * The open-source edition contributes none, because it contributes no screens.
   */
  readonly messages: Readonly<Record<string, Record<string, unknown>>>;
}

/** One screen an edition adds inside the account. */
export interface EditionSection {
  /** The address it lives at, which is a route the open-source repository already declares. */
  readonly path: string;

  /** Key into the merged catalogue for what the bar calls it. */
  readonly label: string;
}

/** The two editions this product is built as. */
export type EditionName = 'community' | 'cloud';

/** What a card an edition adds to a website's overview is handed. */
export interface OverviewPanelProps {
  /** The website the overview is about. */
  readonly site: Site;

  /** The period every card on the overview counts over. */
  readonly window: AnalyticsWindow;
}
