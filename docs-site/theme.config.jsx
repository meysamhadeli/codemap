export default {
  logo: <strong>codemap</strong>,
  project: {
    link: 'https://github.com/meysamhadeli/codemap'
  },
  docsRepositoryBase: 'https://github.com/meysamhadeli/codemap/tree/main/docs-site',
  footer: {
    content: 'codemap documentation'
  },
  useNextSeoProps() {
    return {
      titleTemplate: '%s - codemap'
    }
  }
}
