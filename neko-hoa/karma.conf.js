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
        // Without the flooding flag, Chrome ignores history.replaceState after 200 calls in 10 seconds. The suite
        // makes that many in some orders, and then specs that read the address fail at random.
        flags: ['--no-sandbox', '--disable-gpu', '--disable-dev-shm-usage', '--disable-ipc-flooding-protection'],
      },
    },
  });
};
