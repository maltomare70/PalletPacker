// Integrazione Firebase (Analytics), caricata sia dalla home (/) sia dall'applicazione (/app/).
// La configurazione web di Firebase non è segreta: identifica il progetto, l'accesso ai dati
// si protegge con le regole di sicurezza di Firebase.
// Altri SDK disponibili: https://firebase.google.com/docs/web/setup#available-libraries
import { initializeApp } from "https://www.gstatic.com/firebasejs/13.5.0/firebase-app.js";
import { getAnalytics } from "https://www.gstatic.com/firebasejs/13.5.0/firebase-analytics.js";

// Per Firebase JS SDK v7.20.0 e successive, measurementId è facoltativo
const firebaseConfig = {
  apiKey: "AIzaSyDgGQVhxQ6dgHVFPSZqgRHtQEujgD3eV68",
  authDomain: "palletpacker-335d6.firebaseapp.com",
  projectId: "palletpacker-335d6",
  storageBucket: "palletpacker-335d6.firebasestorage.app",
  messagingSenderId: "467001532456",
  appId: "1:467001532456:web:ef9fa233d43ffec3ac151d",
  measurementId: "G-WRC8TKFKSR"
};

export const app = initializeApp(firebaseConfig);
export const analytics = getAnalytics(app);
