import { BrowserRouter, Navigate, Outlet, Route, Routes } from 'react-router-dom';
import AppLayout from './components/Layout';
import { getUser } from './auth';
import Login from './pages/Login';
import Home from './pages/Home';
import LabDetail from './pages/LabDetail';
import Attempt from './pages/Attempt';
import Record from './pages/Record';
import MyRecords from './pages/MyRecords';
import Publish from './pages/Publish';
import Admin from './pages/Admin';

function RequireAuth() {
  if (!getUser()) return <Navigate to="/login" replace />;
  return <Outlet />;
}

export default function App() {
  return (
    <BrowserRouter>
      <Routes>
        <Route path="/login" element={<Login />} />
        <Route element={<RequireAuth />}>
          <Route element={<AppLayout />}>
            <Route index element={<Home />} />
            <Route path="/labs/:slug" element={<LabDetail />} />
            <Route path="/workspace/:attemptId" element={<Attempt />} />
            <Route path="/workspace/:attemptId/record" element={<Record />} />
            <Route path="/me/records" element={<MyRecords />} />
            <Route path="/publish" element={<Publish />} />
            <Route path="/admin" element={<Admin />} />
          </Route>
        </Route>
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </BrowserRouter>
  );
}
