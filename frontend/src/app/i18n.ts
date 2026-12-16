import i18n, { type BackendModule } from 'i18next'
import { initReactI18next } from 'react-i18next'

const translations: BackendModule = {
  type: 'backend',
  init() {},
  read(language, _namespace, callback) {
    if (language !== 'es' && language !== 'tr') {
      callback(null, {})
      return
    }
    void import('./translations').then(
      ({ translationsFor }) => callback(null, translationsFor(language)),
      (error: unknown) => callback(error instanceof Error ? error : new Error('Translations could not be loaded.'), false),
    )
  },
}

void i18n.use(initReactI18next).use(translations).init({
  lng: 'en', fallbackLng: 'en', supportedLngs: ['en', 'es', 'tr'], load: 'languageOnly',
  keySeparator: false, nsSeparator: false, partialBundledLanguages: true,
  resources: { en: { translation: {} } },
  interpolation: { escapeValue: false },
})

export default i18n
