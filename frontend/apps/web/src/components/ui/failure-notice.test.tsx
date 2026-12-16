import { screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { FailureNotice } from '@/components/ui/failure-notice';
import { ApiError } from '@/lib/api/problem';
import { renderScreen } from '@/test/harness';

describe('what a card says when its question went unanswered', () => {
  it.each([
    ['the engine stayed busy', new ApiError(503, { status: 503 }, 'Busy')],
    ['the answer was lost on its way back', new ApiError(500, null, 'Internal Server Error')],
    ['the engine could not be reached from the dashboard', new ApiError(502, null, 'Bad Gateway')],
  ])('says it is taking longer than usual when %s', (_, error) => {
    renderScreen(<FailureNotice error={error} />);

    expect(screen.getByText('Taking longer than usual')).toBeInTheDocument();
    expect(
      screen.getByText("We couldn't finish this just now. Give it a moment, then try again."),
    ).toBeInTheDocument();
    expect(screen.queryByText('Something went wrong')).not.toBeInTheDocument();
  });

  it('still says something went wrong when the engine described a failure of its own', () => {
    renderScreen(
      <FailureNotice
        error={new ApiError(500, { title: 'Internal Server Error', status: 500 }, 'x')}
      />,
    );

    expect(screen.getByText('Something went wrong')).toBeInTheDocument();
  });

  it('gives a refusal naming its own reason that reason, whatever its status', () => {
    renderScreen(
      <FailureNotice
        error={
          new ApiError(
            503,
            {
              status: 503,
              problems: [{ code: 'PasswordTooShort', description: 'Too short.' }],
            },
            'Refused',
          )
        }
      />,
    );

    expect(screen.queryByText('Taking longer than usual')).not.toBeInTheDocument();
    expect(screen.getByRole('listitem')).toBeInTheDocument();
  });

  it('still says the product cannot be reached when nothing answered at all', () => {
    renderScreen(<FailureNotice error={new ApiError(0, null, 'Failed to fetch')} />);

    expect(screen.getByText("Can't reach Dewiride Analytics")).toBeInTheDocument();
  });
});
