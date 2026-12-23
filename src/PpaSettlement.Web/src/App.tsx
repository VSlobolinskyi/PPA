import { BrowserRouter } from 'react-router';
import './i18n';
import { AppRoutes } from './routes/AppRoutes';
import { WakeNotice } from './shell/WakeNotice';

/** The page: its routes in the browser's address bar, and the notice that outlives a move between them. */
export default function App() {
  return (
    <BrowserRouter>
      <AppRoutes />
      <WakeNotice />
    </BrowserRouter>
  );
}
