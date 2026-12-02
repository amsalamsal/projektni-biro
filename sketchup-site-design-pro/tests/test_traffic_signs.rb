# frozen_string_literal: true

require_relative 'test_helper'
require_relative 'support/fake_sketchup'
%w[settings materials su_canvas model_index editing asset_insert].each do |f|
  require File.join(SdpTest::ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'sketchup', f)
end

# Traffic signs from the user's SketchUp sign set: the catalogue, the models and their placement.
class TestTrafficSigns < Minitest::Test
  include SdpTest
  DICT = 'SiteDesignPro'
  ASSETS = File.join(ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'Assets')

  def signs
    @signs ||= catalog_json('traffic-signs.json')['signs']
  end

  def lib
    @lib ||= AssetLibrary.new(ASSETS, File.join(SHARED, 'catalog'))
  end

  def test_every_sign_has_its_model_and_is_a_choice_of_the_type
    assert_operator signs.length, :>=, 150
    ids = signs.map { |s| s['id'] }
    assert_equal ids.uniq, ids
    ids.each { |id| assert File.file?(File.join(TrafficSigns.dir, "#{id}.skp")), "nema modela za #{id}" }
    type = catalog_json('element-types.json')['types'].find { |t| t['id'] == TrafficSigns::TYPE_ID }
    param = type['parameters'].find { |p| p['key'] == TrafficSigns::PARAM }
    assert_equal ['none'] + ids, param['options']
    labels = catalog_json('builders.json')['optionLabels']
    signs.each { |s| assert_equal s['name'], labels[s['id']] }
    groups = catalog_json('traffic-signs.json')['groups'].map { |g| g['id'] }
    assert_equal groups.sort, signs.map { |s| s['group'] }.uniq.sort
  end

  def test_the_front_view_is_inside_the_sign_and_above_the_ground
    signs.each do |s|
      f = s['face']
      assert_operator f['right'] - f['left'], :>, 100, s['id']
      assert_operator f['bottom'], :>=, 0, s['id']
      refute_empty s['layers'], s['id']
      s['layers'].each { |l| l['faces'].each { |face| face.each { |loop| assert_operator loop.length, :>=, 3, s['id'] } } }
    end
  end

  def test_the_model_library_lists_every_sign_with_its_picture
    index = TrafficSigns.add_to_index(lib.index_data, { TrafficSigns.key('krivina-nalijevo') => 2 }, File.join(SHARED, 'catalog'))
    folder = index['folders'].last
    assert_equal [TrafficSigns::FOLDER, signs.length], [folder['id'], folder['count']]
    entries = index['assets'].select { |a| a['folder'] == TrafficSigns::FOLDER }
    assert_equal signs.map { |s| s['id'] }, entries.map { |a| a['sign'] }
    assert_equal entries.length, entries.map { |a| a['key'] }.uniq.length
    assert(entries.all? { |a| a['assetId'] == TrafficSigns::TYPE_ID && a['hasModel'] })
    groups = catalog_json('traffic-signs.json')['groups'].map { |g| g['name'] }
    assert_equal groups.sort, entries.map { |a| a['subcategory'] }.uniq.sort
    html = File.join(ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'sketchup', 'ui', 'html')
    entries.each { |a| assert File.file?(File.expand_path(a['preview'], html)), "nema slike za #{a['sign']}" }
    assert_equal 2, entries.find { |a| a['sign'] == 'krivina-nalijevo' }['inModel']
    # the other models are still there
    assert_equal lib.index_data['assets'].length + signs.length, index['assets'].length
  end

  def element_with(params)
    lib.element(TrafficSigns::TYPE_ID, params: params, geometry: lib.default_geometry(TrafficSigns::TYPE_ID, [0.0, 0.0, 0.0], 0.0))
  end

  def test_a_sign_keeps_its_own_size_unless_the_element_sets_it
    sign = TrafficSigns.find('opasnost-na-putu', File.join(SHARED, 'catalog'))
    own = TrafficSigns.own_dimensions(sign)
    assert_in_delta 2.222, own['plateBottom'], 1e-9
    assert_equal own, TrafficSigns.target(element_with('signCode' => 'opasnost-na-putu'))
    assert_in_delta 3.5, TrafficSigns.target(element_with('signCode' => 'opasnost-na-putu', 'postHeight' => 3.5))['postHeight'], 1e-9
    assert_nil TrafficSigns.target(element_with({}))
    filled = TrafficSigns.fill('signCode' => 'opasnost-na-putu', 'postHeight' => 3.0)
    assert_equal [3.0, 2.222, 0.556], filled.values_at('postHeight', 'plateBottom', 'plateWidth')
    assert_equal({ 'length' => 2 }, TrafficSigns.fill('length' => 2))
  end

  def test_stretching_lifts_and_scales_the_plate_and_keeps_the_post
    sign = TrafficSigns.find('opasnost-na-putu', File.join(SHARED, 'catalog'))
    own = TrafficSigns.own_dimensions(sign)
    post = [[-0.03, 0.02, 0.0], [0.03, 0.02, 0.0], [-0.03, 0.08, 0.1], [0.03, 0.02, 2.0], [0.03, 0.02, 2.715], [-0.03, 0.08, 2.5]]
    plate = [[-0.278, -0.01, 2.222], [0.278, -0.01, 2.222], [0.0, -0.01, 2.715], [0.01, -0.01, 2.4], [0.2, 0.0, 2.3]]
    pts = post + plate
    assert_nil TrafficSigns::Stretch.for(sign, own, pts)

    up = TrafficSigns::Stretch.for(sign, own.merge('postHeight' => 3.215), pts)
    assert_equal [-0.03, 0.02, 0.0], up.map(post[0])
    assert_equal post[3], up.map(post[3]) # below the plate: stays
    assert_in_delta 3.215, up.map(post[4])[2], 1e-9 # top of the post goes up with the plate
    assert_in_delta 2.722, up.map(plate[0])[2], 1e-9
    assert_in_delta(-0.278, up.map(plate[0])[0], 1e-9)
    assert_match(/opasnost-na-putu h3215 b2722 w556 v493/, up.key)

    big = TrafficSigns::Stretch.for(sign, own.merge('plateWidth' => 1.112, 'plateHeight' => 0.986), pts)
    assert_in_delta(-0.556, big.map(plate[0])[0], 1e-9)
    assert_in_delta 2.222 + 0.986, big.map(plate[2])[2], 1e-9
    assert_in_delta 0.4, big.map(plate[4])[0], 1e-9
    assert_in_delta(-0.03, big.map(post[5])[0], 1e-9) # the post keeps its thickness behind the plate
    assert_in_delta 0.02, big.map(plate[3])[0], 1e-9 # the front of the plate scales also over the post

    # the plate's lower edge wins over the overall height; it cannot go into the foot of the post
    low = TrafficSigns::Stretch.for(sign, own.merge('plateBottom' => 0.0), pts)
    assert_in_delta 2.05, low.map(plate[0])[2], 1e-9
  end

  def test_model_path_only_for_a_chosen_known_sign
    g = lib.default_geometry(TrafficSigns::TYPE_ID, [0.0, 0.0, 0.0], 0.0)
    chosen = lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => 'obavezno-zaustavljanje-stop' }, geometry: g)
    assert_equal File.join(TrafficSigns.dir, 'obavezno-zaustavljanje-stop.skp'), TrafficSigns.model_path(chosen)
    assert_nil TrafficSigns.model_path(lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => 'none' }, geometry: g))
    assert_nil TrafficSigns.model_path(lib.element(TrafficSigns::TYPE_ID, geometry: g))
    assert_nil TrafficSigns.model_path(lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => '../../x' }, geometry: g))
    assert_nil TrafficSigns.model_path(lib.element('furniture.bench', params: { 'signCode' => 'obavezno-zaustavljanje-stop' }, geometry: lib.default_geometry('furniture.bench', [0.0, 0.0, 0.0], 0.0)))
  end

  def test_inserting_a_sign_places_its_own_model
    model = Sketchup::Model.new
    Sketchup.active_model = model
    AssetInsert.instance_variable_set(:@library, lib)
    g = lib.default_geometry(TrafficSigns::TYPE_ID, [4.0, 2.0, 0.0], 0.5)
    ent = AssetInsert.build(model, lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => 'krivina-nalijevo' }, geometry: g), model.entities)
    assert_kind_of Sketchup::ComponentInstance, ent
    assert_equal 'krivina-nalijevo', ent.definition.name
    assert_equal TrafficSigns::TYPE_ID, ent.get_attribute(DICT, 'type')
    assert Editing.managed?(ent)
  end
end
