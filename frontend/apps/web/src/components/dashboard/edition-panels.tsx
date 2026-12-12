'use client';

import { edition } from '@edition';
import type { AnalyticsWindow } from '@/lib/analytics/period';
import type { Site } from '@/lib/api/schemas';

interface EditionPanelsProps {
  readonly site: Site;
  /** The period every card on the overview counts over. */
  readonly window: AnalyticsWindow;
}

/**
 * The cards an edition adds to a website's overview.
 *
 * The slot is public and what fills it may not be. Each card is started afresh whenever the
 * website or the period changes, as every card of the overview's own is, so none of them can show
 * one period's figures beneath another's picture. Keyed by its place among them, because the list
 * is fixed for the life of the bundle. The open-source edition adds none, and this renders nothing.
 */
export function EditionPanels({ site, window }: EditionPanelsProps) {
  const listing = `${site.id}:${window.from}:${window.to}`;

  return edition.overviewPanels.map((Panel, place) => (
    <Panel key={`${place}:${listing}`} site={site} window={window} />
  ));
}
