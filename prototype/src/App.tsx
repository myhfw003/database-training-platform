import { BrowserRouter, Navigate, Outlet, Route, Routes } from 'react-router-dom';
import AppLayout from './components/Layout';
import { getUser } from './auth';
import Login from './pages/Login';
import Courses from './pages/Courses';
import TaskDetail from './pages/TaskDetail';
import Attempt from './pages/Attempt';
import Result from './pages/Result';
import TeacherGrades from './pages/TeacherGrades';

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
            <Route index element={<Navigate to="/courses" replace />} />
            <Route path="/courses" element={<Courses />} />
            <Route path="/tasks/:taskId" element={<TaskDetail />} />
            <Route path="/attempts/:attemptId" element={<Attempt />} />
            <Route path="/attempts/:attemptId/result" element={<Result />} />
            <Route path="/teacher/grades" element={<TeacherGrades />} />
          </Route>
        </Route>
        <Route path="*" element={<Navigate to="/courses" replace />} />
      </Routes>
    </BrowserRouter>
  );
}
