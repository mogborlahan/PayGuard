import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import App from './App';
// The vanilla SPA's design system (admin.css + self-hosted Comfortaa fonts),
// imported first so index.css only has to layer React-only additions on top.
import './styles/admin.css';
import './index.css';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
