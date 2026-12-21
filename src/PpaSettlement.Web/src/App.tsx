import { BrowserRouter } from 'react-router';
import './i18n';
import { AppRoutes } from './routes/AppRoutes';

/** The page: its routes in the browser's address bar. */
export default function App() {
  return (
    <BrowserRouter>
      <AppRoutes />
    </BrowserRouter>
  );
}
