import { screen } from '@testing-library/react';
import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { EditionPanels } from '@/components/dashboard/edition-panels';
import type { OverviewPanelProps } from '@/edition/contract';
import type { AnalyticsWindow } from '@/lib/analytics/period';
import type { Site } from '@/lib/api/schemas';
import { renderScreen } from '@/test/harness';

/**
 * A card that says what it was handed, and how many times it has been drawn since it was started,
 * which is what shows whether it was started afresh.
 */
function Handed({ site, window }: OverviewPanelProps) {
  const [drawnAt] = useState(() => `${window.from} to ${window.to}`);

  return (
    <p>
      {site.domain} from {window.from} to {window.to}, started for {drawnAt}
    </p>
  );
}

/**
 * The open-source edition adds no card, so against the real seam this would render nothing and
 * prove nothing about the slot. The hosted service's edition does add one, so one that does stands
 * in here.
 */
vi.mock('@edition', () => ({
  edition: {
    name: 'cloud',
    signUp: null,
    plan: null,
    notice: null,
    closure: null,
    settingsSections: [],
    overviewPanels: [Handed],
    personalCards: [],
    emailStop: null,
    messages: {},
  },
}));

const SITE: Site = {
  id: '01a013fa-49d6-77be-b65d-20ec86e9df78',
  domain: 'example.com',
  displayName: 'My Blog',
  timeZoneId: 'Asia/Kolkata',
  role: 'owner',
};

const WEEK: AnalyticsWindow = {
  from: '2026-08-11T00:00:00+00:00',
  to: '2026-08-18T00:00:00+00:00',
};

const NEXT_WEEK: AnalyticsWindow = {
  from: '2026-08-18T00:00:00+00:00',
  to: '2026-08-25T00:00:00+00:00',
};

describe('the cards an edition adds to the overview', () => {
  it('are handed the website and the period every other card counts over', () => {
    renderScreen(<EditionPanels site={SITE} window={WEEK} />);

    expect(
      screen.getByText(
        /^example\.com from 2026-08-11T00:00:00\+00:00 to 2026-08-18T00:00:00\+00:00/,
      ),
    ).toBeInTheDocument();
  });

  /**
   * A card kept across a change of period would go on showing what it had already read about the
   * old one, beneath a picture of the new one.
   */
  it('are started afresh when the period changes', () => {
    const { rerender } = renderScreen(<EditionPanels site={SITE} window={WEEK} />);

    rerender(<EditionPanels site={SITE} window={NEXT_WEEK} />);

    expect(
      screen.getByText(/started for 2026-08-18T00:00:00\+00:00 to 2026-08-25T00:00:00\+00:00$/),
    ).toBeInTheDocument();
  });
});
