import { usePrefix } from '@carbon/react';
import { ChevronRight } from '@carbon/react/icons';
import { useEffect, useRef, type ReactNode } from 'react';

export interface ScrollBoxProps {
  /** The id of the element that names the table, and so the box a keyboard scrolls. */
  labelledBy: string;
  /** Carbon's `Table`, whose own wrapper scrolls sideways when the table is wider than the screen. */
  children: ReactNode;
}

/**
 * Marks a table that is cut off at its right edge with a fade and an arrow, and lets a keyboard reach and scroll it.
 * Both follow the measured width, so a table that fits has neither. The attributes are set on Carbon's wrapper
 * directly, since its `Table` passes none to it.
 */
export function ScrollBox({ labelledBy, children }: ScrollBoxProps) {
  const prefix = usePrefix();
  const box = useRef<HTMLDivElement>(null);

  // After every render, since a change of language or of rows changes the table's width.
  useEffect(() => {
    const content = box.current?.querySelector<HTMLElement>(`.${prefix}--data-table-content`);
    if (!content) {
      return;
    }

    const measure = () => {
      // A pixel's tolerance: scrollLeft can be a fraction where the widths are whole.
      const scrolls = content.scrollWidth > content.clientWidth + 1;
      const cut = content.scrollLeft + content.clientWidth < content.scrollWidth - 1;
      box.current?.classList.toggle('scroll-box--cut', cut);
      if (scrolls) {
        content.tabIndex = 0;
        content.setAttribute('role', 'region');
        content.setAttribute('aria-labelledby', labelledBy);
      } else {
        content.removeAttribute('tabindex');
        content.removeAttribute('role');
        content.removeAttribute('aria-labelledby');
      }
    };

    measure();
    content.addEventListener('scroll', measure);
    window.addEventListener('resize', measure);
    // The observer also sees a width that changes with no resize of the window, such as when a font arrives. A browser
    // without it still measures on each render, resize and scroll.
    const observer = typeof ResizeObserver === 'undefined' ? undefined : new ResizeObserver(measure);
    observer?.observe(content);
    if (content.firstElementChild) {
      observer?.observe(content.firstElementChild);
    }
    return () => {
      content.removeEventListener('scroll', measure);
      window.removeEventListener('resize', measure);
      observer?.disconnect();
    };
  });

  return (
    <div ref={box} className="scroll-box">
      {children}
      <span className="scroll-box__arrow" aria-hidden="true">
        <ChevronRight />
      </span>
    </div>
  );
}
