import { useEffect, useState, type KeyboardEvent, type PointerEvent } from 'react';

export interface PlotMarkOptions {
  /** How many marks the plot has. */
  count: number;
  /** The one marked before the reader moves it, from 0. */
  start: number;
  /** How far each key moves the mark, by the key's name. */
  steps: Readonly<Record<string, number>>;
  /** Whether the marks follow one another across the plot or down it. */
  along: 'x' | 'y';
}

/**
 * One mark of a plot, moved by the keyboard or by a pointer, and whether its readout shows: while the plot has the focus
 * or the pointer, until Escape. `handlers` go on the plot, which is one stop of the keyboard, a slider over its marks.
 */
export function usePlotMark({ count, start, steps, along }: PlotMarkOptions) {
  const [marked, setMarked] = useState(start);
  const [pointed, setPointed] = useState(false);
  const [focused, setFocused] = useState(false);
  const [dismissed, setDismissed] = useState(false);
  const shown = (pointed || focused) && !dismissed;

  // Escape puts the readout away wherever the focus is, since a pointer opens it with no focus on the chart.
  useEffect(() => {
    if (!shown) {
      return;
    }
    const onKeyDown = (event: globalThis.KeyboardEvent) => {
      if (event.key === 'Escape') {
        setDismissed(true);
      }
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [shown]);

  const within = (index: number) => Math.min(count - 1, Math.max(0, index));
  const mark = (index: number) => {
    setMarked(within(index));
    setDismissed(false);
  };

  /** Marks what is under the pointer, anywhere across the plot: a mark alone is too thin to aim at. */
  const onPointer = (event: PointerEvent<HTMLElement>) => {
    const { left, top, width, height } = event.currentTarget.getBoundingClientRect();
    const share = along === 'x' ? (event.clientX - left) / width : (event.clientY - top) / height;
    const index = within(Math.floor(share * count));
    setPointed(true);
    // A pointer that stays on the mark it has leaves a dismissed readout away.
    if (index !== marked || event.type === 'pointerdown') {
      mark(index);
    }
  };

  const handlers = {
    onKeyDown: (event: KeyboardEvent) => {
      const step = steps[event.key];
      if (step !== undefined && !event.ctrlKey && !event.altKey && !event.metaKey) {
        event.preventDefault();
        mark(marked + step);
      }
    },
    onPointerMove: onPointer,
    onPointerDown: onPointer,
    onPointerLeave: () => {
      setPointed(false);
      setDismissed(false);
    },
    onFocus: () => setFocused(true),
    onBlur: () => {
      setFocused(false);
      setDismissed(false);
    },
  };

  return { marked, shown, handlers };
}
