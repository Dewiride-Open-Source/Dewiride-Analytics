import { edition } from '@edition';
import { redirect } from 'next/navigation';
import { SIGN_IN } from '@/lib/routes';

/**
 * Stopping a message sent on a schedule, from the link inside it.
 *
 * The route is written once and publicly; what fills it comes from the compiled edition, and reads
 * what it needs from its own address. The open-source edition sends nothing on a schedule, so this
 * address puts somebody on the sign-in screen instead of showing them a dead end.
 */
export default function EmailStopPage() {
  const EmailStop = edition.emailStop;

  if (!EmailStop) {
    redirect(SIGN_IN);
  }

  return (
    <div className="flex flex-1 items-center justify-center px-4 py-10 sm:py-16">
      <EmailStop />
    </div>
  );
}
