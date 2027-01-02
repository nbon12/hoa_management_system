// Karma configuration for the neko-hoa unit suite.
// The default `ChromeHeadless` works locally; CI uses the `ChromeHeadlessCI` launcher below, which
// adds `--no-sandbox` (required in the unprivileged GitHub Actions container).
module.exports = function (config) {
  config.set({
    basePath: '',
    frameworks: ['jasmine', '@angular-devkit/build-angular'],
    plugins: [
      require('karma-jasmine'),
      require('karma-chrome-launcher'),
      require('karma-jasmine-html-reporter'),
      require('karma-coverage'),
      require('@angular-devkit/build-angular/plugins/karma'),
    ],
    client: {
      jasmine: {},
      clearContext: false,
    },
    jasmineHtmlReporter: {
      suppressAll: true,
    },
    coverageReporter: {
      dir: require('path').join(__dirname, './coverage/neko-hoa'),
      subdir: '.',
      reporters: [{ type: 'html' }, { type: 'text-summary' }],
    },
    reporters: ['progress', 'kjhtml'],
    browsers: ['Chrome'],
    restartOnFileChange: true,
    customLaunchers: {
      ChromeHeadlessCI: {
        base: 'ChromeHeadless',
        // Chrome ignores history.replaceState and pushState after 200 in a few seconds, and the whole suite
        // makes more. Then a random test that sets the address fails.
        flags: ['--no-sandbox', '--disable-gpu', '--disable-dev-shm-usage', '--disable-ipc-flooding-protection'],
      },
    },
  });
};
