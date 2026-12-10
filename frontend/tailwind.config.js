export default {
  darkMode: ['class'],
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        background: 'var(--bg)',
        foreground: 'var(--text)',
        primary: 'var(--primary)',
        border: 'var(--border)',
      },
    },
  },
  plugins: [],
}
