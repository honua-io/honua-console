#!/usr/bin/env python3
"""Run the agent-reflection browser journey on the server's customer Compose package."""
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

import yaml

from quickstart_diagnostics import (REDACTED, CommandFailed, DetailedError, Redactor, describe_failure, publish_report,
                                   read_error_body, scrub_tree, stream_redacted)
from quickstart_secrets import read_install_secrets

ROOT = Path(__file__).resolve().parents[2]
INSTALL = ROOT / 'e2e' / '.agent-reflection-private'
SERVER_SOURCE = ROOT / 'e2e' / 'server-source'
# The disposable KMS the publish journey uses; the server refuses quickstart init without a managed key ring.
TEST_KMS = ROOT / 'e2e' / 'kms'
COMPOSE_FILES = ('compose.yaml', 'compose.executor.yaml', 'compose.executor.image.yaml', 'compose.auth.override.yaml')
SERVER_IMAGE = os.environ['HONUA_CONSOLE_E2E_SERVER_IMAGE']
CONSOLE_IMAGE = os.environ['HONUA_CONSOLE_E2E_CONSOLE_IMAGE']
EXECUTOR_IMAGE = os.environ['HONUA_REFLECTION_EXECUTOR_IMAGE']
# Every secret the harness learns is added here, so failure text can never print one.
REDACTOR = Redactor()


def run(args, *, cwd=ROOT, env=None, timeout=600, label=None):
    result = subprocess.run(args, cwd=cwd, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout)
    if result.returncode:
        raise CommandFailed(label or Path(args[0]).name, result.returncode, result.stderr)
    return result.stdout.decode().strip()


def compose(*args):
    command = ['docker', 'compose', '--project-directory', str(INSTALL)]
    for file in COMPOSE_FILES:
        command.extend(['-f', str(INSTALL / file)])
    return run([*command, *args], label=f'docker compose {args[0]}')


def request(url, key, data):
    payload = json.dumps(data).encode()
    req = urllib.request.Request(url, data=payload, headers={'X-API-Key': key, 'Content-Type': 'application/json'})
    try:
        with urllib.request.urlopen(req, timeout=30) as response:
            return json.load(response)
    except urllib.error.HTTPError as error:
        raise DetailedError(f'Admin setup {urllib.parse.urlsplit(url).path} returned HTTP {error.code}',
                            read_error_body(error)) from None


def wait_idp():
    import ssl
    context = ssl._create_unverified_context()  # Test-only local Keycloak certificate.
    url = 'https://127.0.0.1:18443/realms/honua/.well-known/openid-configuration'
    deadline = time.monotonic() + 120
    while time.monotonic() < deadline:
        try:
            with urllib.request.urlopen(url, context=context, timeout=5) as response:
                if response.status == 200:
                    return
        except (OSError, urllib.error.URLError):
            time.sleep(2)
    raise RuntimeError('The local OIDC realm did not become ready')


def wait_console():
    deadline = time.monotonic() + 120
    while time.monotonic() < deadline:
        try:
            with urllib.request.urlopen('http://127.0.0.1:15274/version.json', timeout=5) as response:
                if response.status == 200:
                    return
        except (OSError, urllib.error.URLError):
            time.sleep(2)
    raise RuntimeError('The Console did not become ready')


def runtime_identity():
    observed = {}
    for name, requested, services in (
        ('server', SERVER_IMAGE, ('honua', 'compose-manager')),
        ('console', CONSOLE_IMAGE, ('console',)),
        ('executor', EXECUTOR_IMAGE, ('compose-executor',)),
    ):
        image_id = run(['docker', 'image', 'inspect', requested, '--format', '{{.Id}}'])
        revision = run(['docker', 'image', 'inspect', requested, '--format', '{{index .Config.Labels "org.opencontainers.image.revision"}}'])
        digests = json.loads(run(['docker', 'image', 'inspect', requested, '--format', '{{json .RepoDigests}}']) or 'null') or []
        if '@' in requested and requested.split('@', 1)[1] not in [item.split('@', 1)[-1] for item in digests]:
            raise RuntimeError(f'{name} digest is absent from the local image receipt')
        for service in services:
            container = compose('ps', '-q', service)
            if not container or run(['docker', 'inspect', container, '--format', '{{.Image}}']) != image_id:
                raise RuntimeError(f'{service} is not running the selected image')
        observed[name] = {'requested': requested, 'imageId': image_id, 'repoDigests': digests, 'sourceRevision': revision}
    observed['suiteSourceRevision'] = os.environ.get('GITHUB_SHA')
    output = ROOT / 'artifacts/studio-customer/agent-runtime-identity.json'
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(observed, indent=2) + '\n')


def install_idp_certs(source, target):
    """Copy the test certificate and key into the private install for Keycloak and the server's TLS listener."""
    shutil.copyfile(source / 'kc.crt', target / 'kc.crt')
    # The testbed step chowns kc.key to Keycloak's uid 1000, so copy it as root to keep that owner;
    # Keycloak (uid 1000) and the server image's user both read this ephemeral per-run test key,
    # which stays inside the private install directory.
    run(['sudo', 'install', '-o', '1000', '-g', '0', '-m', '0644', str(source / 'kc.key'), str(target / 'kc.key')],
        label='sudo install kc.key')


def build_server_tls_environment(auth_env, tls_env):
    """Wire the quickstart servers to the private local Keycloak and HTTPS listener."""
    environment = dict(auth_env)
    environment['PUBLIC_BASE_URL'] = 'http://127.0.0.1:15274'
    environment['Oidc__Generic__Authority'] = environment['Oidc__Generic__Authority'].replace(':8443', ':18443')
    # Private-network OIDC discovery and backchannel calls are permitted only in Development/Test.
    environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
    environment.update(tls_env)
    return environment


def test_kms_environment():
    lines = (TEST_KMS / 'environment').read_text().splitlines()
    return dict(line.split('=', 1) for line in lines if line and not line.startswith('#'))


def uses_test_kms():
    return {'env_file': './kms/environment', 'depends_on': {'kms': {'condition': 'service_healthy'}}}


def console_services(server_tls):
    """Server, management server and Console wiring. Both servers take the Console's CSRF and OIDC token
    exchange only over HTTPS, so each listens on :8445 with the test certificate (SANs honua, compose-manager)."""
    certs = ['./auth/certs:/certs:ro']
    return {
        'kms': {'extends': {'file': './kms/compose.yaml', 'service': 'kms'}},
        'honua': {'environment': server_tls, 'volumes': certs, **uses_test_kms()},
        'compose-manager': {'environment': server_tls, 'volumes': certs, **uses_test_kms()},
        'console': {'image': CONSOLE_IMAGE, 'ports': ['127.0.0.1:15274:8080'],
                    'environment': {'ASPNETCORE_ENVIRONMENT': 'Development', 'ASPNETCORE_HTTP_PORTS': '8080',
                                    'HONUA_SERVER_BASE_URL': 'https://honua:8445',
                                    'HONUA_MANAGER_BASE_URL': 'https://compose-manager:8445',
                                    'SSL_CERT_FILE': '/certs/kc.crt',
                                    'Honua__Console__Auth__Mode': 'Dev'},
                    'volumes': certs},
    }


def setup():
    if INSTALL.exists():
        raise RuntimeError('The isolated quickstart directory already exists')
    run([sys.executable, str(SERVER_SOURCE / 'scripts/docker/package_quickstart.py'),
         '--server-image', SERVER_IMAGE, '--executor-image', EXECUTOR_IMAGE, '--worker-image', SERVER_IMAGE,
         '--version', '2026.1-rc.2', '--output', str(INSTALL)])
    # Reserve distinct local ports before the product initializer writes its private defaults.
    (INSTALL / '.env').write_text('HONUA_HTTP_PORT=18090\nHONUA_GRPC_PORT=18091\nHONUA_MANAGER_PORT=18092\n')
    os.chmod(INSTALL / '.env', 0o600)
    shutil.copytree(TEST_KMS, INSTALL / 'kms')
    run([sys.executable, str(INSTALL / 'quickstart.py'), '--init-only'], cwd=INSTALL,
        env={**os.environ, **test_kms_environment()})
    # honua-server #6888 writes the secrets to secrets/<lower-case key>; an rc.1-layout install keeps them in .env.
    values = read_install_secrets(INSTALL)
    REDACTOR.add(*values.values())
    auth = INSTALL / 'auth'
    (auth / 'certs').mkdir(parents=True)
    (auth / 'realm').mkdir()
    install_idp_certs(ROOT / 'e2e/playwright/live-auth/certs', auth / 'certs')
    for file in (ROOT / 'e2e/playwright/live-auth/realm').glob('*.json'):
        parsed = json.loads(file.read_text())
        rendered = json.dumps(parsed).replace(':5274', ':15274').replace(':8443', ':18443')
        (auth / 'realm' / file.name).write_text(rendered)
    source = yaml.safe_load((ROOT / 'e2e/docker-compose.auth.yml').read_text())['services']
    keycloak = source['keycloak']
    keycloak['ports'] = ['127.0.0.1:18443:18443']
    keycloak['environment']['KC_HTTPS_PORT'] = '18443'
    keycloak['environment']['KC_HOSTNAME'] = keycloak['environment']['KC_HOSTNAME'].replace(':8443', ':18443')
    keycloak['volumes'] = ['./auth/certs:/opt/keycloak/certs:ro', './auth/realm:/opt/keycloak/data/import:ro']
    server_auth = source['honua-server']['environment']
    # The Console's operator bearer exchange is accepted only over HTTPS with a CSRF token, so the
    # server also listens on :8445 with the test certificate (its SAN includes `honua`).
    tls_env = yaml.safe_load((ROOT / 'e2e/docker-compose.server-tls.yml').read_text())['services']['honua-server']['environment']
    server_tls = build_server_tls_environment(server_auth, tls_env)
    override = {'services': {'keycloak': keycloak, **console_services(server_tls)}}
    (INSTALL / COMPOSE_FILES[-1]).write_text(json.dumps(override))
    os.chmod(INSTALL / COMPOSE_FILES[-1], 0o600)
    compose('up', '-d', '--wait', '--wait-timeout', '300')
    wait_idp()
    wait_console()
    runtime_identity()
    manager, server = 'http://127.0.0.1:18092', 'http://127.0.0.1:18090'
    def new_key(base, admin, name):
        value = request(base + '/api/v1/admin/api-keys/', admin, {'name': name, 'permissions': ['admin:*']})
        REDACTOR.add(value['data']['key'])
        return value['data']
    manager_proposer = new_key(manager, values['HONUA_MANAGER_ADMIN_PASSWORD'], 'agent-proposer')
    manager_approver = new_key(manager, values['HONUA_MANAGER_ADMIN_PASSWORD'], 'human-approver')
    server_proposer = new_key(server, values['HONUA_ADMIN_PASSWORD'], 'agent-importer')
    server_approver = new_key(server, values['HONUA_ADMIN_PASSWORD'], 'human-publisher-approver')
    actors = {
        'HONUA_REFLECTION_MANAGER_PROPOSER': manager_proposer['key'],
        'HONUA_REFLECTION_MANAGER_APPROVER': manager_approver['key'],
        'HONUA_REFLECTION_SERVER_PROPOSER': server_proposer['key'],
        'HONUA_REFLECTION_SERVER_APPROVER': server_approver['key'],
        'HONUA_REFLECTION_MANAGER_ACTOR': 'apikey:api-key:' + manager_proposer['apiKey']['id'],
        'HONUA_REFLECTION_SERVER_ACTOR': 'apikey:api-key:' + server_proposer['apiKey']['id'],
    }
    connection = {'name': 'agent-reflection-db', 'host': 'postgres', 'port': 5432, 'databaseName': 'honua',
                  'username': 'honua', 'password': values['POSTGRES_PASSWORD'], 'provider': 'postgis',
                  'sslRequired': False, 'sslMode': 'Disable'}
    request(server + '/api/v1/admin/connections/', actors['HONUA_REFLECTION_SERVER_APPROVER'], connection)
    realm = json.loads(next((auth / 'realm').glob('*.json')).read_text())
    customer = next(user for user in realm['users'] if user['username'] == 'customer')
    customer_password = next(c['value'] for c in customer['credentials'] if c['type'] == 'password')
    REDACTOR.add(customer_password)
    actors.update({
        'HONUA_REFLECTION_CUSTOMER_USER': 'customer',
        'HONUA_REFLECTION_CUSTOMER_PASSWORD': customer_password,
        'HONUA_REFLECTION_CONSOLE_URL': 'http://127.0.0.1:15274',
        'HONUA_REFLECTION_MANAGER_URL': manager, 'HONUA_REFLECTION_SERVER_URL': server,
        'HONUA_REFLECTION_COMPOSE_DIR': str(INSTALL), 'HONUA_REFLECTION_CONNECTION_NAME': 'agent-reflection-db',
        'HONUA_CONSOLE_E2E_CONSOLE_IMAGE': CONSOLE_IMAGE,
    })
    return actors


def run_playwright(env, *, playwright_dir=ROOT / 'e2e/playwright', raw_report=INSTALL / 'agent-reflection-results.raw.json',
                   report=ROOT / 'artifacts/studio-customer/agent-reflection-results.json', out=sys.stdout):
    """Run the agent-reflection project; only redacted output, report and test results leave this function."""
    # The child receives the test credentials. Playwright call logs echo filled values, so its merged output is
    # redacted before it reaches the job log, its JSON report is written privately and published redacted,
    # and its output directory (uploaded as test-results/) is scrubbed, on success and failure alike.
    env = dict(env, PLAYWRIGHT_JSON_OUTPUT_FILE=str(raw_report))
    try:
        child = subprocess.Popen([str(Path(playwright_dir) / 'node_modules/.bin/playwright'), 'test',
                                  '--config=playwright.live.config.ts', '--project=agent-reflection', '--reporter=list,json'],
                                 cwd=playwright_dir, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                 text=True, errors='replace', bufsize=1)
        with child:
            stream_redacted(child.stdout, out, REDACTOR)
        return child.returncode
    finally:
        try:
            publish_report(raw_report, report, REDACTOR)
        finally:
            # Runs even when publishing the report fails: test-results/ is uploaded regardless.
            scrub_tree(Path(playwright_dir) / 'test-results', REDACTOR)


LOGGED_SERVICES = ('honua', 'compose-manager', 'console', 'keycloak')
# Tokens issued at run time are unknown to the redactor; logs leave the runner in a public artifact.
RUNTIME_TOKEN = re.compile(r'(?i)(bearer\s+)\S+|eyJ[\w-]+\.[\w-]+\.[\w-]*')
CONTAINER_LOG = ROOT / 'artifacts/studio-customer/agent-reflection-containers.log'


def publish_container_logs(target=CONTAINER_LOG):
    """After a failed journey, keep the redacted server, Console and IdP logs; a log failure never hides the cause."""
    try:
        text = compose('logs', '--no-color', '--timestamps', *LOGGED_SERVICES)
    except (CommandFailed, OSError, subprocess.TimeoutExpired) as error:
        text = f'container logs unavailable: {type(error).__name__}'
    target.parent.mkdir(parents=True, exist_ok=True)
    redacted = RUNTIME_TOKEN.sub(lambda match: (match.group(1) or '') + REDACTED, REDACTOR.redact(text))
    target.write_text(redacted + '\n')


def main():
    if len(sys.argv) != 2 or sys.argv[1] not in ('run', 'clean'):
        raise RuntimeError('Specify run or clean')
    if sys.argv[1] == 'clean':
        if INSTALL.exists() and all((INSTALL / file).exists() for file in COMPOSE_FILES):
            compose('down', '-v')
        return
    env = dict(os.environ, **setup())
    REDACTOR.add_install_secrets(INSTALL)
    returncode = run_playwright(env)
    if returncode:
        publish_container_logs()
        raise RuntimeError(f'Agent reflection Playwright failed with exit code {returncode}')


if __name__ == '__main__':
    try:
        main()
    except Exception as error:  # noqa: BLE001 - report every failure, redacted, instead of a traceback.
        REDACTOR.add_install_secrets(INSTALL)
        print('Agent quickstart journey failed: ' + describe_failure(error, REDACTOR), file=sys.stderr)
        sys.exit(1)
