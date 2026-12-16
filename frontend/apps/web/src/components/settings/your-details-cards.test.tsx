import { screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { YourDetails } from '@/components/settings/your-details';
import { engineDoing, respondWith } from '@/test/engine';
import { renderScreen } from '@/test/harness';

/** A card standing in for one an edition adds. */
function EditionCard() {
  return <p>A choice the edition adds</p>;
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
    overviewPanels: [],
    personalCards: [EditionCard],
    emailStop: null,
    messages: {},
  },
}));

const ME = {
  id: '0195f7e0-0000-7000-8000-000000000001',
  emailAddress: 'ada@example.com',
  displayName: 'Ada Lovelace',
};

describe('the cards an edition adds to your own details', () => {
  it('shows them under the password', () => {
    engineDoing(async () => respondWith(200, ME));

    renderScreen(<YourDetails />, { signedInAs: ME });

    const card = screen.getByText('A choice the edition adds');
    const password = screen.getByRole('button', { name: 'Change password' });

    expect(password.compareDocumentPosition(card) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });
});
