'use client';

import { ChevronDown, ChevronLeft, ChevronRight, type LucideIcon } from 'lucide-react';
import { type NumberFormatOptions, useFormatter, useTranslations } from 'next-intl';
import type { ReactNode, Ref } from 'react';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { shareOf } from '@/lib/analytics/share';
import { cn } from '@/lib/styling';

/**
 * The parts every "busiest first" list on the dashboard is built from.
 *
 * Pages, places and software are four lists of the same shape asking four questions, and the
 * shape is what makes them comparable: a row means the same thing on each, a bar is drawn to the
 * same rule, and a share is taken against the same kind of whole. Keeping the shape in one file
 * is what stops the fourth list drifting a little from the first.
 *
 * Beside them are the parts a closed set is built from — a handful of kinds that account for the
 * whole a card states, drawn as a ring and named in a list rather than ranked against each other.
 */

interface RankedRowBase {
  /** What the row is called. Written by the caller, which knows how its own names read. */
  readonly name: ReactNode;
  /** The whole name, where it may have been cut short to fit. */
  readonly hint?: string;
  /**
   * The direction the name runs in, where it runs one way whatever it is written in: a page's
   * address, which is read left to right even where a part of it is written right to left.
   * Left out, the name sets its own direction from the first letter it holds.
   */
  readonly dir?: 'ltr';
  /** The counts beside it, already written out in the reader's language. */
  readonly detail: ReactNode;
  /** How many this row had. */
  readonly part: number;
  /** The leading row in the whole period, which the bar is drawn against. */
  readonly most: number;
  /**
   * Where the row holds more than its own line: the row becomes the control that shows and hides
   * it, and what it holds is passed as its children.
   */
  readonly opens?: RankedRowOpening;
  /**
   * Whether rows beside it open. One that does not keeps the arrow's room, so every name on the
   * list starts in one place.
   */
  readonly besideOpeners?: boolean;
  /** What the row opens to, set beneath it and clear of its bar. */
  readonly children?: ReactNode;
}

interface RankedRowOpening {
  /** Whether what the row holds is on screen. */
  readonly open: boolean;
  /** The element holding it, which the row says it controls. Present whether open or not. */
  readonly controls: string;
  readonly onToggle: () => void;
}

/**
 * How a row ends: as a share of the period, or as a figure of its own.
 *
 * Exactly one of the two, and the types say so. A list of pages by how often they were read ends
 * in a share, because a row only means something against everything it was drawn from; a list by
 * how long they held somebody ends in a length of time, which is not a share of anything. Letting
 * a caller supply both would let one silently win.
 */
type RankedRowEnding =
  | { readonly whole: number; readonly figure?: never }
  | { readonly figure: ReactNode; readonly whole?: never };

type RankedRowProps = RankedRowBase & RankedRowEnding;

/**
 * One row of a ranked list.
 *
 * The bar behind it is the row drawn rather than written, and it is hidden from anyone reading
 * rather than looking: the figures beside it say the same thing in words and numbers. It is drawn
 * against the leading row in the whole period rather than the leading row on screen, so a row
 * means the same thing wherever in the list it is met.
 *
 * A row that opens is a button from edge to edge, so it is as easy to press on a phone as the row
 * is to see, and says whether it is open to anybody who cannot see the arrow turn.
 */
export function RankedRow({
  name,
  hint,
  dir,
  detail,
  part,
  whole,
  most,
  figure,
  opens,
  besideOpeners = false,
  children,
}: RankedRowProps) {
  const format = useFormatter();

  // Isolating the name's direction keeps a right-to-left one from rearranging the figures beside
  // it, and a long one that had to be cut short can still be read by resting on it.
  const called = (
    <bdi dir={dir} className="min-w-0 truncate text-sm text-foreground sm:flex-1" title={hint}>
      {name}
    </bdi>
  );

  const marked = opens !== undefined || besideOpeners;

  const line = (
    <>
      {marked ? (
        <span className="flex min-w-0 items-start gap-1.5 sm:flex-1">
          <OpeningArrow open={opens?.open} />
          {called}
        </span>
      ) : (
        called
      )}
      {/* Stacked on a phone, the figures start where the name does rather than under the arrow. */}
      <span
        className={cn(
          'flex items-center justify-between gap-3 sm:justify-end',
          marked ? 'ps-5.5 sm:ps-0' : null,
        )}
      >
        <span className="text-sm text-foreground-muted tabular-nums">{detail}</span>
        {/*
          Wide enough for a share and free to grow for anything longer, so a page read to the
          very bottom does not wrap its own figure onto a second line.
        */}
        <span className="min-w-12 shrink-0 whitespace-nowrap text-right text-sm font-medium text-foreground tabular-nums">
          {whole === undefined ? figure : writeShare(part, whole, format)}
        </span>
      </span>
    </>
  );

  return (
    <li>
      <div className="relative isolate rounded-md">
        <span
          aria-hidden
          className="absolute inset-y-0 left-0 -z-10 rounded-md bg-accent-soft"
          style={{ width: width(part, most) }}
        />
        {opens === undefined ? (
          <div className={ROW_LAYOUT}>{line}</div>
        ) : (
          <button
            type="button"
            aria-expanded={opens.open}
            aria-controls={opens.controls}
            onClick={opens.onToggle}
            className={cn(
              ROW_LAYOUT,
              'w-full rounded-md text-start transition-colors hover:bg-surface-muted/60',
              'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-strong',
            )}
          >
            {line}
          </button>
        )}
      </div>
      {children}
    </li>
  );
}

/** How a row's name and figures sit: stacked on a phone, one line from a tablet up. */
const ROW_LAYOUT = 'flex flex-col gap-1 px-2.5 py-2 sm:flex-row sm:items-center sm:gap-5';

/**
 * The arrow in front of a row that opens, level with the first line of its name: pointing along
 * the line while closed and down once open. A row that does not open keeps the room it takes.
 */
function OpeningArrow({ open }: { readonly open: boolean | undefined }) {
  if (open === undefined) {
    return <span aria-hidden className="size-4 shrink-0" />;
  }

  return (
    <ChevronDown
      aria-hidden
      className={cn(
        'mt-0.5 size-4 shrink-0 text-foreground-muted transition-transform motion-reduce:transition-none',
        open ? null : '-rotate-90 rtl:rotate-90',
      )}
    />
  );
}

interface SplitListProps {
  /** The ring, and anything that belongs with it, set beside the list rather than above it. */
  readonly ring: ReactNode;
  readonly children: ReactNode;
}

/**
 * A ring and the list that names its parts.
 *
 * Side by side once there is room for both, one above the other on a phone. The ring is the
 * summary and the list is the answer: the words carry the figures, and the ring carries the
 * proportion between them at a glance.
 */
export function SplitList({ ring, children }: SplitListProps) {
  return (
    // Measured against the card rather than against the screen. Two of these cards sit side by
    // side on a wide window and are narrower there than the same card is on a tablet, so a rule
    // written against the window would put the ring beside the list exactly where there is least
    // room for it. Beside the list, the ring is centred on it until a part is opened, and then
    // stays level with the parts it draws rather than drifting down beside what the part opened to.
    <div className="@container">
      <div className="flex flex-col gap-5 @2xl:flex-row @2xl:items-center @2xl:gap-6 @2xl:has-[[aria-expanded=true]]:items-start">
        <div className="flex shrink-0 flex-col items-center gap-3">{ring}</div>
        <ul className="flex min-w-0 flex-1 flex-col">{children}</ul>
      </div>
    </div>
  );
}

interface SplitRowProps {
  /**
   * The colour this part is drawn in on the ring, as a class.
   *
   * Left out where the row is named by something carrying its own colour already, since a dot
   * beside it would only say the same thing twice.
   */
  readonly fill?: string;
  /** What the part is called. Written by the caller, which knows how its own names read. */
  readonly name: ReactNode;
  /** The counts beside it, already written out in the reader's language. */
  readonly detail: ReactNode;
  /** How many this part had. */
  readonly part: number;
  /** Everything the part is measured against. */
  readonly whole: number;
  /**
   * Where the part holds more than its own line: the row becomes the control that shows and hides
   * it, and what it holds is passed as its children.
   */
  readonly opens?: RankedRowOpening;
  /**
   * Whether rows beside it open. One that does not keeps the arrow's room, so every dot on the list
   * sits in one place.
   */
  readonly besideOpeners?: boolean;
  /** What the part opens to, set beneath it. */
  readonly children?: ReactNode;
}

/**
 * One part of a whole, named and counted.
 *
 * A row is stacked on a phone and one line from a tablet up. Left to wrap on its own, the share
 * drops onto a line of its own against the left edge, which reads as a mistake rather than as the
 * same figure every row above it lines up on.
 *
 * A part that opens is a button across the whole row, as a ranked row is, and says whether it is
 * open to anybody who cannot see the arrow turn.
 */
export function SplitRow({
  fill,
  name,
  detail,
  part,
  whole,
  opens,
  besideOpeners = false,
  children,
}: SplitRowProps) {
  const format = useFormatter();
  const arrow = opens !== undefined || besideOpeners ? <OpeningArrow open={opens?.open} /> : null;

  const line = (
    <>
      {/*
        A row marked with a colour keeps its dot against its name and lets the name wrap on its
        own; the dot landing on a line above the word it belongs to reads as a mistake. A row
        named by something that carries its own colour is free to wrap between its parts, since
        those are two things rather than one.
      */}
      {fill === undefined ? (
        <span className="flex flex-wrap items-center gap-x-2 gap-y-1 sm:flex-1">
          {arrow}
          {name}
        </span>
      ) : (
        <span className="flex min-w-0 items-center gap-2 sm:flex-1">
          {arrow}
          <span aria-hidden className={`size-2.5 shrink-0 rounded-full ${fill}`} />
          {name}
        </span>
      )}
      {/* Stacked on a phone, the figures start where the name does rather than under the arrow. */}
      <span
        className={cn(
          'flex items-center justify-between gap-3 sm:justify-end',
          arrow === null ? null : 'ps-6 sm:ps-0',
        )}
      >
        <span className="text-sm text-foreground-muted tabular-nums">{detail}</span>
        <span className="w-12 shrink-0 text-right text-sm font-medium text-foreground tabular-nums">
          {writeShare(part, whole, format)}
        </span>
      </span>
    </>
  );

  return (
    <li className="border-t border-border py-2.5 first:border-t-0 first:pt-0">
      {opens === undefined ? (
        <div className={SPLIT_LAYOUT}>{line}</div>
      ) : (
        // Reaching a little past the row on either side, so the shade a pointer raises sits around
        // the words rather than against them, without moving them from where every other row has them.
        <button
          type="button"
          aria-expanded={opens.open}
          aria-controls={opens.controls}
          onClick={opens.onToggle}
          className={cn(
            SPLIT_LAYOUT,
            '-mx-2 -my-1 w-[calc(100%+1rem)] rounded-md px-2 py-1 text-start transition-colors hover:bg-surface-muted/60',
            'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-strong',
          )}
        >
          {line}
        </button>
      )}
      {children}
    </li>
  );
}

/** How a part's name and figures sit: stacked on a phone, one line from a tablet up. */
const SPLIT_LAYOUT = 'flex flex-col gap-1 sm:flex-row sm:items-center sm:gap-3';

interface RankedNavProps {
  /** What this steps through, for somebody who reaches it without seeing the list. */
  readonly label: string;
  /** How many rows were passed over to reach the slice on screen. */
  readonly offset: number;
  /** How many rows are on screen. */
  readonly shown: number;
  /** How many rows the period holds altogether. */
  readonly total: number;
  /** How far one step moves. */
  readonly step: number;
  /** Whether the next slice is still being read. */
  readonly busy: boolean;
  readonly onMove: (offset: number) => void;
}

/**
 * The step through a list too long to show at once.
 *
 * Absent rather than disabled when everything already fits on one screen: two dead arrows under a
 * list of four rows is chrome for its own sake.
 */
export function RankedNav({ label, offset, shown, total, step, busy, onMove }: RankedNavProps) {
  const t = useTranslations('dashboard.list');
  const last = offset + shown;

  if (total <= shown && offset === 0) {
    return null;
  }

  return (
    <nav
      aria-label={label}
      className="flex items-center justify-between gap-3 border-t border-border pt-4"
    >
      <Button
        tone="secondary"
        size="sm"
        disabled={offset === 0 || busy}
        onClick={() => onMove(Math.max(offset - step, 0))}
      >
        <ChevronLeft aria-hidden className="size-4" />
        {t('previous')}
      </Button>
      <p aria-live="polite" className="text-sm text-foreground-muted tabular-nums">
        {t('showing', { first: offset + 1, last, total })}
      </p>
      <Button
        tone="secondary"
        size="sm"
        disabled={last >= total || busy}
        onClick={() => onMove(offset + step)}
      >
        {t('next')}
        <ChevronRight aria-hidden className="size-4" />
      </Button>
    </nav>
  );
}

interface ListSwitchOption<TValue extends string> {
  readonly value: TValue;
  readonly label: string;
  /**
   * A picture instead of the words, where the words would crowd the card.
   *
   * The label is still what the control announces and still what a screen reader reads out; the
   * picture only replaces what is printed.
   */
  readonly icon?: LucideIcon;
}

interface ListSwitchProps<TValue extends string> {
  /** What the choice is about, for somebody who reaches it without seeing the card. */
  readonly label: string;
  /** The ways the list can be read, in the order they are offered. */
  readonly options: readonly ListSwitchOption<TValue>[];
  readonly value: TValue;
  readonly onChange: (value: TValue) => void;
}

/**
 * Which way a list is read.
 *
 * One card read several ways rather than several cards, because they answer the same question at
 * different levels of detail and nobody wants all of them on screen at once. A radio group rather
 * than tabs: what changes is which answer is shown, not which panel is open. On a phone every way
 * is large enough to press with a thumb.
 */
export function ListSwitch<TValue extends string>({
  label,
  options,
  value,
  onChange,
}: ListSwitchProps<TValue>) {
  return (
    <div
      role="radiogroup"
      aria-label={label}
      className="inline-flex rounded-md border border-border bg-surface p-0.5"
    >
      {options.map((option) => {
        const chosen = option.value === value;
        const Picture = option.icon;

        return (
          <button
            key={option.value}
            type="button"
            role="radio"
            aria-checked={chosen}
            aria-label={Picture ? option.label : undefined}
            title={Picture ? option.label : undefined}
            onClick={() => onChange(option.value)}
            className={cn(
              'inline-flex min-h-10 items-center justify-center rounded-sm py-1.5 text-sm font-medium transition-colors sm:min-h-0',
              Picture ? 'min-w-10 px-2.5 sm:min-w-0' : 'px-3',
              'focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent-strong',
              // In forced colours the shade that marks the choice is painted out, and only colours of
              // the system's own, with its backplate off, show which one it is.
              'aria-checked:forced-colors:bg-[Highlight] aria-checked:forced-colors:text-[HighlightText] aria-checked:forced-colors:forced-color-adjust-none',
              chosen
                ? 'bg-accent-soft text-accent-strong'
                : 'text-foreground-muted hover:text-foreground',
            )}
          >
            {Picture ? <Picture aria-hidden className="size-4" /> : option.label}
          </button>
        );
      })}
    </div>
  );
}

interface ListEmptyProps {
  readonly icon: LucideIcon;
  readonly title: string;
  readonly body: string;
  /**
   * The one thing that would change the state, where there is one.
   *
   * Inside the card rather than under it, because it belongs to the message: an action floating
   * beneath a bordered box reads as belonging to whatever comes next on the screen.
   */
  readonly action?: ReactNode;
  /**
   * Lets a screen put focus on the heading, for when a reader has to be brought back to this card
   * — a panel opened from it that took its action away while it was open.
   */
  readonly headingRef?: Ref<HTMLHeadingElement>;
  /**
   * Where its heading stands among the screen's: beneath the screen's own name by default, and a
   * level further down where the card stands under a heading of its own.
   */
  readonly level?: 2 | 3;
}

/**
 * What a list shows before it has anything to show.
 *
 * A designed state rather than an absence: a heading, the reason there is nothing, and no
 * apology. Every list on the dashboard wears the same one so that a quiet website reads as a
 * quiet website rather than as four different kinds of nothing.
 */
export function ListEmpty({
  icon: Icon,
  title,
  body,
  action,
  headingRef,
  level = 2,
}: ListEmptyProps) {
  const Heading = level === 3 ? 'h3' : 'h2';

  return (
    <Card className="flex flex-col items-center gap-2 px-6 py-14 text-center">
      <span
        aria-hidden
        className="mb-2 flex size-12 items-center justify-center rounded-full bg-accent-soft"
      >
        <Icon className="size-5 text-accent-strong" />
      </span>
      <Heading
        ref={headingRef}
        tabIndex={headingRef === undefined ? undefined : -1}
        className="text-base font-semibold text-balance text-foreground"
      >
        {title}
      </Heading>
      <p className="max-w-sm text-sm text-pretty text-foreground-muted">{body}</p>
      {action === undefined ? null : <div className="mt-4">{action}</div>}
    </Card>
  );
}

/** The placeholder a list stands in while its first answer is being read. */
export function ListWaiting() {
  return <div className="h-64 animate-pulse rounded-lg border border-border bg-surface-muted" />;
}

/** A row's bar, drawn against the busiest row and never quite vanishing. */
function width(part: number, most: number): string {
  return `${Math.max(shareOf(part, most) * 100, 2)}%`;
}

/** Below this a share has no whole per cent to round to. */
const WHOLE_PERCENT = 0.01;

/** From this a share would round to the whole, though something else is still there. */
const ROUNDS_TO_THE_WHOLE = 0.995;

/**
 * How much of a period one row accounts for.
 *
 * A share too small to round to a whole per cent is written to its first digit instead. Further down
 * a long list every row would otherwise read as nought, which says nobody was there when somebody
 * was. A share just short of the whole is written just short of it, rounded down, for the same reason:
 * 100% beside a row that holds something says it holds nothing.
 */
export function writeShare(
  part: number,
  whole: number,
  format: ReturnType<typeof useFormatter>,
): string {
  const share = shareOf(part, whole);

  return format.number(share, shareWriting(share));
}

/** How a share is written, by how near it is to nothing or to the whole. */
function shareWriting(share: number): NumberFormatOptions {
  if (share > 0 && share < WHOLE_PERCENT) {
    return { style: 'percent', maximumSignificantDigits: 1 };
  }

  if (share >= ROUNDS_TO_THE_WHOLE && share < 1) {
    return { style: 'percent', maximumFractionDigits: 1, roundingMode: 'floor' };
  }

  return { style: 'percent', maximumFractionDigits: 0 };
}
