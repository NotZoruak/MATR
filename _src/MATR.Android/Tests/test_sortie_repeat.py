"""使用真实 MaaFramework 调试控制器检查次数限制，不操作游戏。"""
import ctypes as c
import json
import os
from pathlib import Path

root = Path(__file__).resolve().parents[3]
work = root / 'temp/sortie-repeat-regression'
(work / 'pipeline').mkdir(parents=True, exist_ok=True)
os.add_dll_directory(str(root / 'runtimes/win-x64/native'))
lib = c.CDLL(str(root / 'runtimes/win-x64/native/MaaFramework.dll'))

def bind(name, result, *args):
    fn = getattr(lib, name)
    fn.restype = result
    fn.argtypes = list(args)
    return fn

ptr, text, number, flag = c.c_void_p, c.c_char_p, c.c_int64, c.c_uint8
create_resource = bind('MaaResourceCreate', ptr)
load = bind('MaaResourcePostBundle', number, ptr, text)
resource_wait = bind('MaaResourceWait', c.c_int32, ptr, number)
create_controller = bind('MaaCustomControllerCreate', ptr, ptr, ptr)
set_image = bind('MaaImageBufferSetEncoded', flag, ptr, ptr, c.c_uint64)
set_string = bind('MaaStringBufferSet', flag, ptr, text)
one_arg = c.CFUNCTYPE(flag, ptr)
two_args = c.CFUNCTYPE(flag, ptr, ptr)
features_type = c.CFUNCTYPE(c.c_uint64, ptr)
connected_callback = one_arg(lambda arg: 1)
uuid_callback = two_args(lambda arg, buffer: set_string(buffer, b'regression-only'))
features_callback = features_type(lambda arg: 0)
image_bytes = (root / 'assets/resource/logo/MATR.png').read_bytes()
image_buffer = c.create_string_buffer(image_bytes)
screen_callback = two_args(lambda arg, buffer: set_image(buffer, image_buffer, len(image_bytes)))
class ControllerCallbacks(c.Structure):
    _fields_ = [(name, ptr) for name in ('connect','connected','request_uuid','get_features','start_app','stop_app','screencap','click','swipe','touch_down','touch_move','touch_up','click_key','input_text','key_down','key_up','scroll','relative_move','shell','inactive','get_info')]
callbacks = ControllerCallbacks()
for name, callback in (('connect',connected_callback),('connected',connected_callback),('request_uuid',uuid_callback),('get_features',features_callback),('screencap',screen_callback)):
    setattr(callbacks,name,c.cast(callback,ptr))
connect = bind('MaaControllerPostConnection', number, ptr)
controller_wait = bind('MaaControllerWait', c.c_int32, ptr, number)
create_tasker = bind('MaaTaskerCreate', ptr)
bind_resource = bind('MaaTaskerBindResource', flag, ptr, ptr)
bind_controller = bind('MaaTaskerBindController', flag, ptr, ptr)
post = bind('MaaTaskerPostTask', number, ptr, text, text)
wait = bind('MaaTaskerWait', c.c_int32, ptr, number)
callback_type = c.CFUNCTYPE(None, ptr, text, text, ptr)
add_sink = bind('MaaTaskerAddContextSink', number, ptr, callback_type, ptr)
destroy_tasker = bind('MaaTaskerDestroy', None, ptr)
destroy_resource = bind('MaaResourceDestroy', None, ptr)
destroy_controller = bind('MaaControllerDestroy', None, ptr)

fragment = json.loads((root / '_src/MATR.Android/resources/tasks/sortie.json').read_text(encoding='utf-8'))
for count in (1, 3, 7):
    overrides = fragment['task'][0]['pipeline_override']
    names = ('MatrAndroidSortieEntry', 'MatrAndroidSortieRunRound', 'MatrAndroidSortieFinish', 'S_CompleteRound')
    nodes = {name: dict(overrides[name]) for name in names}
    nodes['MatrAndroidSortieRunRound']['max_hit'] = count
    # 用空操作代替实际出阵，保留真实完成与计数流程。
    nodes['Sortie'] = {'next': ['S_CompleteRound']}
    for node in nodes.values():
        node.update(pre_delay=0, post_delay=0, rate_limit=0)
    (work / 'pipeline/test.json').write_text(json.dumps(nodes, ensure_ascii=False), encoding='utf-8')
    resource = create_resource()
    assert resource_wait(resource, load(resource, str(work).encode())) == 3000
    controller = create_controller(c.byref(callbacks), None)
    assert controller_wait(controller, connect(controller)) == 3000
    tasker = create_tasker()
    assert bind_resource(tasker, resource) and bind_controller(tasker, controller)
    completed = []
    @callback_type
    def sink(handle, message, details, arg):
        if message == b'Node.Action.Succeeded':
            event = json.loads(details)
            if event.get('name') == 'S_CompleteRound':
                completed.append(event['name'])
    add_sink(tasker, sink, None)
    result = wait(tasker, post(tasker, b'MatrAndroidSortieEntry', b'{}'))
    assert result == 3000, ("任务应正常完成", result)
    assert len(completed) == count, (count, len(completed), result)
    destroy_tasker(tasker)
    destroy_controller(controller)
    destroy_resource(resource)
    print(f'次数 {count}：实际完成 {len(completed)} 圈', flush=True)

# 资源获取后的修行按钮均未出现时，应立即回到正常作战分支。
import time
interruption = json.loads((root / 'assets/resource/base/pipeline/Interruption.json').read_text(encoding='utf-8'))
node = dict(interruption['IsTrainingApplication'])
node.update(fragment['task'][0]['pipeline_override']['IsTrainingApplication'])
node['recognition'] = {'type': 'DirectHit'}
node.update(pre_delay=0, post_delay=0, repeat_delay=0, rate_limit=0)
nodes = {
    'IsTrainingApplication': node,
    'ClickTrainingApplication': {'recognition': {'type': 'DirectHit'}, 'inverse': True},
    'CancelTrainingApplication': {'recognition': {'type': 'DirectHit'}, 'inverse': True},
    'S_DetectWhereAmI': {'pre_delay': 0, 'post_delay': 0}
}
(work / 'pipeline/test.json').write_text(json.dumps(nodes, ensure_ascii=False), encoding='utf-8')
clicks = []
click_type = c.CFUNCTYPE(flag, c.c_int32, c.c_int32, ptr)
click_callback = click_type(lambda x, y, arg: clicks.append((x, y)) or 1)
callbacks.click = c.cast(click_callback, ptr)
resource = create_resource()
assert resource_wait(resource, load(resource, str(work).encode())) == 3000
controller = create_controller(c.byref(callbacks), None)
assert controller_wait(controller, connect(controller)) == 3000
tasker = create_tasker()
assert bind_resource(tasker, resource) and bind_controller(tasker, controller)
started = time.monotonic()
result = wait(tasker, post(tasker, b'IsTrainingApplication', b'{}'))
elapsed = time.monotonic() - started
assert result == 3000 and len(clicks) == 1 and elapsed < 2, (result, len(clicks), elapsed)
destroy_tasker(tasker)
destroy_controller(controller)
destroy_resource(resource)
print(f'资源获取后返回作战流程：点击 {len(clicks)} 次，用时 {elapsed:.2f} 秒', flush=True)
