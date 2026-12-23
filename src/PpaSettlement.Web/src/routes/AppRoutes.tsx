import { Navigate, Route, Routes, useParams } from 'react-router';
import { AboutScreen } from '../screens/AboutScreen';
import { CorrectionScreen } from '../screens/CorrectionScreen';
import { CurrentInvoiceScreen } from '../screens/CurrentInvoiceScreen';
import { CustomersScreen } from '../screens/CustomersScreen';
import { FeaturesScreen } from '../screens/FeaturesScreen';
import { HomeScreen } from '../screens/HomeScreen';
import { HowItWorksScreen } from '../screens/HowItWorksScreen';
import { InvoiceScreen } from '../screens/InvoiceScreen';
import { MonthInvoicesScreen } from '../screens/MonthInvoicesScreen';
import { NotFoundScreen } from '../screens/NotFound';
import { RunScreen } from '../screens/RunScreen';
import { useScrollToTop } from './useScrollToTop';

/** `/t/:tenant` has no screen of its own: it shows the tenant's customers. */
function TenantHome() {
  const { tenant = '' } = useParams();
  return <Navigate to={`/t/${encodeURIComponent(tenant)}/customers`} replace />;
}

/**
 * The page's routes. The tenant is part of each tenant's path; the language is not in the path at all, so a link
 * reads the same in either language.
 */
export function AppRoutes() {
  useScrollToTop();
  return (
    <Routes>
      <Route path="/" element={<HomeScreen />} />
      <Route path="/features" element={<FeaturesScreen />} />
      <Route path="/how-it-works" element={<HowItWorksScreen />} />
      <Route path="/about" element={<AboutScreen />} />
      <Route path="/t/:tenant" element={<TenantHome />} />
      <Route path="/t/:tenant/customers" element={<CustomersScreen />} />
      <Route path="/t/:tenant/customers/:customerId/invoices" element={<MonthInvoicesScreen />} />
      <Route path="/t/:tenant/customers/:customerId/correction" element={<CorrectionScreen />} />
      <Route path="/t/:tenant/customers/:customerId/current-invoice" element={<CurrentInvoiceScreen />} />
      <Route path="/t/:tenant/invoices/:invoiceId" element={<InvoiceScreen />} />
      <Route path="/t/:tenant/runs/:runId" element={<RunScreen />} />
      <Route path="*" element={<NotFoundScreen />} />
    </Routes>
  );
}
