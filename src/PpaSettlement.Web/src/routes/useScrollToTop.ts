import { useLayoutEffect, useRef } from 'react';
import { useLocation, useNavigationType } from 'react-router';

/**
 * Starts a newly opened path at its top, which the browser does only for a page it loads itself. Back and forward are
 * left to the browser, which returns to where the reader was; so is a change of the query or the hash alone.
 */
export function useScrollToTop(): void {
  const { pathname } = useLocation();
  const navigation = useNavigationType();
  const shown = useRef(pathname);

  useLayoutEffect(() => {
    if (shown.current === pathname) {
      return;
    }
    shown.current = pathname;
    if (navigation !== 'POP') {
      document.documentElement.scrollTop = 0;
    }
  }, [pathname, navigation]);
}
