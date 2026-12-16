'use client';

import { type QueryClient, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  beginPasswordReset,
  type ChosenPassword,
  type Credentials,
  claimInstall,
  completePasswordReset,
  describeSession,
  type InstallationDetails,
  signIn,
  signOut,
} from '@/lib/api/endpoints';
import type { Session } from '@/lib/api/schemas';
import { organizationKey, sitesKey } from './keys';

export const sessionKey = ['session'] as const;

/**
 * Who is here, and whether this install has an owner yet.
 *
 * Every screen waits on this before deciding what to draw. It is asked again only as every read
 * is, when the answer was "not now", so an engine restarting for a few seconds does not put a
 * reader in front of a screen saying it cannot be reached, while a stopped one still says so
 * within seconds.
 */
export function useSession() {
  return useQuery({
    queryKey: sessionKey,
    queryFn: ({ signal }) => describeSession(signal),
    staleTime: 60_000,
  });
}

export function useSignIn() {
  const cache = useQueryClient();

  return useMutation({
    mutationFn: async (credentials: Credentials) => signIn(credentials, proofFrom(cache)),
    onSuccess: (session) => {
      cache.setQueryData(sessionKey, session);
      void cache.invalidateQueries({ queryKey: sitesKey });
      void cache.invalidateQueries({ queryKey: organizationKey });
    },
  });
}

export function useSignOut() {
  const cache = useQueryClient();

  return useMutation({
    mutationFn: async () => signOut(proofFrom(cache)),
    onSuccess: (session) => {
      cache.setQueryData(sessionKey, session);
      // Removed rather than marked stale: leaving one person's list of websites, or the people in
      // their account, in memory while the next person signs in is how the wrong name appears for
      // a moment on a shared machine.
      cache.removeQueries({ queryKey: sitesKey });
      cache.removeQueries({ queryKey: organizationKey });
    },
  });
}

export function useClaimInstall() {
  const cache = useQueryClient();

  return useMutation({
    mutationFn: async (details: InstallationDetails) => claimInstall(details, proofFrom(cache)),
    onSuccess: (installation) => {
      // Claiming an install signs the new owner in, so what is known about the session afterwards
      // is written straight from the answer instead of being asked for again.
      cache.setQueryData<Session>(sessionKey, {
        setupCompleted: true,
        user: installation.user,
        token: installation.token,
        closure: null,
      });
      void cache.invalidateQueries({ queryKey: sitesKey });
    },
  });
}

/**
 * Asks the engine to send a way back into an account.
 *
 * There is nothing to put in the cache afterwards. The engine says nothing about whether the
 * address belongs to an account, so the only thing the screen learns is that the request arrived.
 */
export function useBeginPasswordReset() {
  const cache = useQueryClient();

  return useMutation({
    mutationFn: async (emailAddress: string) => beginPasswordReset(emailAddress, proofFrom(cache)),
  });
}

/**
 * Sets a new password from a link.
 *
 * Nobody is signed in by this. Holding the link proves the mailbox and nothing else, and the
 * password that was just chosen is what the sign-in screen then asks for.
 */
export function useCompletePasswordReset() {
  const cache = useQueryClient();

  return useMutation({
    mutationFn: async (chosen: ChosenPassword) => completePasswordReset(chosen, proofFrom(cache)),
  });
}

/**
 * The proof-of-origin value the engine last issued.
 *
 * It belongs to the identity it was issued to and a new one arrives with every answer that
 * changes who is signed in, so it is read at the moment of use rather than held in a component.
 */
export function proofFrom(cache: QueryClient): string {
  const proof = cache.getQueryData<Session>(sessionKey)?.token;

  if (!proof) {
    throw new Error('No session has been read yet, so nothing can be submitted.');
  }

  return proof;
}
