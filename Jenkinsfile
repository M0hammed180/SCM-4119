pipeline {
  agent any
  options { timestamps() }
  environment { JWT_SECRET = credentials('scm-jwt-secret') }
  stages {
    stage('Build, test, image, deploy') {
      steps { sh './tools/pipeline.sh' }
    }
  }
  post { always { archiveArtifacts artifacts: 'logs/*.log', allowEmptyArchive: true } }
}
